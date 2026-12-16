using System.Data;
using Microsoft.EntityFrameworkCore;
using Modules.Orders.Entities;
using Npgsql;
using NpgsqlTypes;

namespace Modules.Orders.Persistence;

// Bulk test data for performance testing (Requirement 3): fills orders."Orders" and orders."OrderItems"
// via PostgreSQL binary COPY so list queries and composite indexes can be benchmarked on large tables.
public static class OrderSeeder
{
    private const int Seed = 42;
    private const int SecondsPerYear = 365 * 24 * 60 * 60;
    private static readonly string[] StatusNames = Enum.GetNames<OrderStatus>();

    /// <summary>
    /// Streams <paramref name="orderCount"/> orders (each with <paramref name="itemsPerOrder"/> lines)
    /// into PostgreSQL using deterministic two-pass binary COPY, then runs ANALYZE so EXPLAIN plans
    /// immediately use accurate row statistics.
    /// Set <paramref name="otherCustomersCount"/> &gt; 0 to distribute orders across multiple users for
    /// realistic (UserId, CreatedAt) index selectivity testing.
    /// </summary>
    public static async Task SeedOrdersAsync(
        OrdersDbContext context,
        Guid customerId,
        Guid productId,
        string productName,
        decimal unitPrice,
        int orderCount = 200_000,
        int itemsPerOrder = 2,
        int otherCustomersCount = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(itemsPerOrder);
        ArgumentOutOfRangeException.ThrowIfNegative(unitPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(otherCustomersCount);

        if (await context.Orders.AnyAsync(cancellationToken)) return;

        var now = DateTime.UtcNow;
        var otherCustomerIds = CreateOtherCustomerIds(otherCustomersCount);

        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere) await connection.OpenAsync(cancellationToken);

        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            // Pass 1: stream Orders directly into COPY without buffering 600k structs in RAM
            var ordersRng = new Random(Seed);
            await using (var writer = await connection.BeginBinaryImportAsync(
                """COPY orders."Orders" ("Id", "UserId", "Status", "TotalPrice", "CreatedAt") FROM STDIN (FORMAT BINARY)""",
                cancellationToken))
            {
                for (var i = 0; i < orderCount; i++)
                {
                    var orderId = NextGuid(ordersRng);
                    var targetCustomerId = PickCustomerId(ordersRng, customerId, otherCustomerIds);
                    var createdAt = now.AddSeconds(-ordersRng.Next(0, SecondsPerYear));
                    var statusName = StatusNames[ordersRng.Next(StatusNames.Length)];
                    var total = 0m;

                    for (var j = 0; j < itemsPerOrder; j++)
                    {
                        _ = NextGuid(ordersRng); // advance RNG identically to Pass 2
                        var quantity = ordersRng.Next(1, 6);
                        total += unitPrice * quantity;
                    }

                    await writer.StartRowAsync(cancellationToken);
                    await writer.WriteAsync(orderId, NpgsqlDbType.Uuid, cancellationToken);
                    await writer.WriteAsync(targetCustomerId, NpgsqlDbType.Uuid, cancellationToken);
                    await writer.WriteAsync(statusName, NpgsqlDbType.Varchar, cancellationToken);
                    await writer.WriteAsync(total, NpgsqlDbType.Numeric, cancellationToken);
                    await writer.WriteAsync(createdAt, NpgsqlDbType.TimestampTz, cancellationToken);
                }

                await writer.CompleteAsync(cancellationToken);
            }

            // Pass 2: replay the identical RNG stream to write matching OrderItems rows
            var itemsRng = new Random(Seed);
            await using (var writer = await connection.BeginBinaryImportAsync(
                """COPY orders."OrderItems" ("Id", "OrderId", "ProductId", "ProductName", "UnitPrice", "Quantity", "CreatedAt") FROM STDIN (FORMAT BINARY)""",
                cancellationToken))
            {
                for (var i = 0; i < orderCount; i++)
                {
                    var orderId = NextGuid(itemsRng);
                    _ = PickCustomerId(itemsRng, customerId, otherCustomerIds);
                    var createdAt = now.AddSeconds(-itemsRng.Next(0, SecondsPerYear));
                    _ = itemsRng.Next(StatusNames.Length);

                    for (var j = 0; j < itemsPerOrder; j++)
                    {
                        var itemId = NextGuid(itemsRng);
                        var quantity = itemsRng.Next(1, 6);

                        await writer.StartRowAsync(cancellationToken);
                        await writer.WriteAsync(itemId, NpgsqlDbType.Uuid, cancellationToken);
                        await writer.WriteAsync(orderId, NpgsqlDbType.Uuid, cancellationToken);
                        await writer.WriteAsync(productId, NpgsqlDbType.Uuid, cancellationToken);
                        await writer.WriteAsync(productName, NpgsqlDbType.Varchar, cancellationToken);
                        await writer.WriteAsync(unitPrice, NpgsqlDbType.Numeric, cancellationToken);
                        await writer.WriteAsync(quantity, NpgsqlDbType.Integer, cancellationToken);
                        await writer.WriteAsync(createdAt, NpgsqlDbType.TimestampTz, cancellationToken);
                    }
                }

                await writer.CompleteAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            // Refresh planner statistics immediately so EXPLAIN ANALYZE picks composite indexes right away
            await using var analyzeCmd = new NpgsqlCommand(
                """ANALYZE orders."Orders"; ANALYZE orders."OrderItems";""",
                connection);
            await analyzeCmd.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            if (openedHere) await connection.CloseAsync();
        }
    }

    private static Guid[] CreateOtherCustomerIds(int count)
    {
        if (count == 0) return Array.Empty<Guid>();

        var rng = new Random(Seed + 1000);
        var ids = new Guid[count];
        for (var i = 0; i < count; i++)
        {
            ids[i] = NextGuid(rng);
        }

        return ids;
    }

    private static Guid PickCustomerId(Random random, Guid primaryCustomerId, Guid[] otherCustomerIds)
    {
        if (otherCustomerIds.Length == 0) return primaryCustomerId;

        var slot = random.Next(otherCustomerIds.Length + 1);
        return slot == 0 ? primaryCustomerId : otherCustomerIds[slot - 1];
    }

    private static Guid NextGuid(Random random)
    {
        Span<byte> bytes = stackalloc byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }
}