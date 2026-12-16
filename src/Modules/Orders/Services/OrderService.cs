using Grpc.Core;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Modules.Orders.Contracts;
using Modules.Orders.Entities;
using Modules.Orders.Interfaces;
using Modules.Orders.Persistence;
using Modules.Orders.Persistence.Outbox;
using Shared.Data;
using Shared.Integration.Inventory.V1;
using Shared.Messaging;
using Shared.Queries;
using Shared.Results;

namespace Modules.Orders.Services;

public class OrderService : IOrderService
{
    private static readonly TimeSpan ReserveRpcTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReleaseRpcTimeout = TimeSpan.FromSeconds(2);
    private const int MaxReleaseAttempts = 2;

    private readonly OrdersDbContext _dbContext;         // primary: writes + read-before-write
    private readonly OrdersReadDbContext _readDbContext; // read replica
    private readonly ReadRouter _readRouter;
    private readonly ISender _sender;
    private readonly InventoryService.InventoryServiceClient _inventoryClient;
    private readonly OutboxSignal _outboxSignal;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        OrdersDbContext dbContext,
        OrdersReadDbContext readDbContext,
        ReadRouter readRouter,
        ISender sender,
        InventoryService.InventoryServiceClient inventoryClient,
        OutboxSignal outboxSignal,
        ILogger<OrderService> logger)
    {
        _dbContext = dbContext;
        _readDbContext = readDbContext;
        _readRouter = readRouter;
        _sender = sender;
        _inventoryClient = inventoryClient;
        _outboxSignal = outboxSignal;
        _logger = logger;
    }

    public async Task<Result<OrderResponse>> CreateOrderAsync(Guid userId, string customerEmail, CreateOrderRequest request)
    {
        if (request.Items is null || request.Items.Count == 0)
            return Result<OrderResponse>.Failure(Error.Validation("Order must contain at least one item."));

        // Normalize and merge duplicate product lines so OrderItems and Inventory reservations stay 1:1
        var mergedQuantities = new Dictionary<Guid, int>();
        foreach (var item in request.Items)
        {
            if (item.Quantity <= 0)
                return Result<OrderResponse>.Failure(Error.Validation($"Invalid quantity for product {item.ProductId}."));

            mergedQuantities[item.ProductId] =
                mergedQuantities.TryGetValue(item.ProductId, out var existing)
                    ? existing + item.Quantity
                    : item.Quantity;
        }

        // 1. VALIDATION PHASE: Fetch unique products once and verify they exist in the catalog
        var productIds = mergedQuantities.Keys.ToList();
        var products = await _sender.Send(new GetProductsByIdsQuery(productIds));
        var productsById = products.ToDictionary(p => p.Id);

        foreach (var productId in productIds)
        {
            if (!productsById.ContainsKey(productId))
                return Result<OrderResponse>.Failure(Error.NotFound($"Product {productId} was not found."));
        }

        // Pre-generate the order so OrderId acts as the idempotency key for gRPC Reserve/Release
        var items = mergedQuantities
            .Select(kvp =>
            {
                var product = productsById[kvp.Key];
                return new OrderItem(kvp.Key, product.Name, product.Price, kvp.Value);
            })
            .ToList();

        var order = new Order(userId, items);

        // 2. RESERVATION PHASE: Single atomic gRPC call reserves all lines (all or nothing)
        var reserveRequest = new ReserveItemsRequest { OrderId = order.Id.ToString() };
        reserveRequest.Items.AddRange(order.Items.Select(i => new ReservationItem
        {
            ProductId = i.ProductId.ToString(),
            Quantity = i.Quantity
        }));

        try
        {
            var reservation = await _inventoryClient.ReserveItemsAsync(
                reserveRequest,
                deadline: DateTime.UtcNow.Add(ReserveRpcTimeout));

            if (!reservation.Success)
            {
                _logger.LogInformation(
                    "Inventory rejected reservation for order {OrderId} with status {Status}",
                    order.Id, reservation.Status);

                var message = DescribeReservationFailure(reservation, productsById);
                var error = reservation.Status == ReservationStatus.InvalidRequest
                    ? Error.Validation(message)
                    : Error.Conflict(message);

                return Result<OrderResponse>.Failure(error);
            }
        }
        catch (RpcException ex)
        {
            _logger.LogWarning(
                ex,
                "Inventory ReserveItems RPC failed for order {OrderId} with status {StatusCode}",
                order.Id, ex.StatusCode);

            if (MayHaveCommittedOnServer(ex.StatusCode))
            {
                await ReleaseReservationAsync(order.Id, reason: $"reserve_rpc_{ex.StatusCode.ToString().ToLowerInvariant()}");
            }

            var error = ex.StatusCode == StatusCode.InvalidArgument
                ? Error.Validation(DescribeRpcFailure(ex.StatusCode))
                : Error.Unavailable(DescribeRpcFailure(ex.StatusCode));

            return Result<OrderResponse>.Failure(error);
        }

        // 3. CREATION PHASE: Persist order + transactional outbox event in one DB transaction
        try
        {
            _dbContext.Orders.Add(order);

            _dbContext.OutboxMessages.Add(OutboxMessage.From(
                OrderEventTopology.OrderCreatedRoutingKey,
                new OrderCreatedEvent(
                    order.Id,
                    order.UserId,
                    customerEmail,
                    order.TotalPrice,
                    order.Items.Select(i => new OrderCreatedItem(i.ProductId, i.ProductName, i.UnitPrice, i.Quantity)).ToList(),
                    order.CreatedAt)));

            await _dbContext.SaveChangesAsync();
            _outboxSignal.Notify();
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to persist order {OrderId}; initiating inventory compensation",
                order.Id);

            await ReleaseReservationAsync(order.Id, reason: "order_persistence_failed");
            throw; // Unexpected storage failures are logged and formatted as 500 by the global handler.
        }

        return Result<OrderResponse>.Success(MapToResponse(order));
    }

    private static bool MayHaveCommittedOnServer(StatusCode statusCode) =>
        statusCode is StatusCode.DeadlineExceeded
            or StatusCode.Cancelled
            or StatusCode.Unknown
            or StatusCode.Internal
            or StatusCode.Aborted;

    private static string DescribeRpcFailure(StatusCode statusCode) => statusCode switch
    {
        StatusCode.Unavailable =>
            "The inventory service is unavailable. Please try again later.",
        StatusCode.DeadlineExceeded =>
            "Inventory service did not respond in time. Please try again shortly.",
        StatusCode.InvalidArgument =>
            "Order contains invalid inventory parameters.",
        _ =>
            "Could not verify inventory at this time. Please try again."
    };

    private static string DescribeReservationFailure(
        ReserveItemsResponse reservation,
        IReadOnlyDictionary<Guid, ProductSummary> productsById)
    {
        string NameOf(string productId) =>
            Guid.TryParse(productId, out var id) && productsById.TryGetValue(id, out var p)
                ? p.Name
                : productId;

        switch (reservation.Status)
        {
            case ReservationStatus.InsufficientStock:
                var shortage = reservation.Shortages.FirstOrDefault();
                if (shortage is not null)
                {
                    var extraCount = reservation.Shortages.Count - 1;
                    var suffix = extraCount > 0 ? $" (+{extraCount} more item(s) short)" : string.Empty;
                    return $"Insufficient stock for '{NameOf(shortage.ProductId)}'. Requested: {shortage.RequestedQuantity}, Available: {shortage.AvailableQuantity}.{suffix}";
                }
                break;

            case ReservationStatus.ProductsNotFound:
                var missing = reservation.MissingProductIds.FirstOrDefault();
                if (missing is not null)
                    return $"Product '{NameOf(missing)}' is not available in inventory.";
                break;

            case ReservationStatus.InvalidRequest:
                return string.IsNullOrWhiteSpace(reservation.Message)
                    ? "Invalid order items."
                    : reservation.Message;
        }

        return string.IsNullOrWhiteSpace(reservation.Message)
            ? "Inventory reservation failed."
            : $"Inventory reservation failed: {reservation.Message}";
    }

    // --- SAGA COMPENSATION: Retries transient failures and logs critical alerts on unrecoverable leaks ---
    private async Task ReleaseReservationAsync(Guid orderId, string reason)
    {
        var request = new ReleaseOrderRequest
        {
            OrderId = orderId.ToString(),
            Reason = reason
        };

        for (var attempt = 1; attempt <= MaxReleaseAttempts; attempt++)
        {
            try
            {
                var response = await _inventoryClient.ReleaseOrderAsync(
                    request,
                    deadline: DateTime.UtcNow.Add(ReleaseRpcTimeout));

                if (response.Success)
                {
                    _logger.LogInformation(
                        "Inventory release completed for order {OrderId} (Status={Status}, Reason={Reason})",
                        orderId, response.Status, reason);
                    return;
                }

                _logger.LogWarning(
                    "Inventory release returned unsuccessful response for order {OrderId} (Status={Status}, Message={Message}, Attempt={Attempt})",
                    orderId, response.Status, response.Message, attempt);
            }
            catch (RpcException ex) when (attempt < MaxReleaseAttempts && IsTransientRpcError(ex.StatusCode))
            {
                _logger.LogWarning(
                    ex,
                    "Transient error releasing inventory for order {OrderId} (Attempt {Attempt}/{MaxAttempts}); retrying",
                    orderId, attempt, MaxReleaseAttempts);
                await Task.Delay(200 * attempt);
            }
            catch (Exception ex)
            {
                _logger.LogCritical(
                    ex,
                    "COMPENSATION_FAILED: Could not release reserved inventory for order {OrderId} (Reason={Reason}). Manual or scheduled reconciliation required.",
                    orderId, reason);
                return;
            }
        }

        _logger.LogCritical(
            "COMPENSATION_FAILED: Exhausted {MaxAttempts} attempts releasing inventory for order {OrderId} (Reason={Reason}). Manual or scheduled reconciliation required.",
            MaxReleaseAttempts, orderId, reason);
    }

    private static bool IsTransientRpcError(StatusCode statusCode) =>
        statusCode is StatusCode.Unavailable
            or StatusCode.DeadlineExceeded
            or StatusCode.Internal
            or StatusCode.Aborted;

    public async Task<Result<OrderResponse>> GetOrderAsync(Guid orderId)
    {
        var order = await _readRouter.ReadAsync<OrdersDbContext, Order?>(_dbContext, _readDbContext,
            (db, ct) => db.Orders
                .AsNoTracking()
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct));

        if (order == null)
            return Result<OrderResponse>.Failure(Error.NotFound("Order not found."));

        return Result<OrderResponse>.Success(MapToResponse(order));
    }

    public async Task<Result<PaginatedOrdersResponse>> GetOrdersAsync(
        Guid? userId,
        int page = 1,
        int pageSize = 20)
    {
        if (page < 1 || pageSize < 1 || pageSize > 100 || (long)(page - 1) * pageSize > int.MaxValue)
            return Result<PaginatedOrdersResponse>.Failure(Error.Validation("Invalid pagination parameters."));

        var orders = await _readRouter.ReadAsync<OrdersDbContext, List<Order>>(_dbContext, _readDbContext,
            (db, ct) =>
            {
                IQueryable<Order> query = db.Orders
                    .AsNoTracking()
                    .Include(o => o.Items);

                if (userId.HasValue)
                    query = query.Where(o => o.UserId == userId.Value);

                return query
                    .OrderByDescending(o => o.CreatedAt)
                    .ThenByDescending(o => o.Id)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize + 1)
                    .ToListAsync(ct);
            });

        return Result<PaginatedOrdersResponse>.Success(new PaginatedOrdersResponse(
            orders.Take(pageSize).Select(MapToResponse).ToList(),
            orders.Count > pageSize));
    }

    public async Task<Result<OrderResponse>> UpdateOrderStatusAsync(Guid orderId, UpdateOrderStatusRequest request)
    {
        if (!Enum.TryParse<OrderStatus>(request.Status, ignoreCase: true, out var newStatus) || !Enum.IsDefined(newStatus))
            return Result<OrderResponse>.Failure(Error.Validation("Invalid order status."));

        var order = await _dbContext.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId);

        if (order == null)
            return Result<OrderResponse>.Failure(Error.NotFound("Order not found."));

        var oldStatus = order.Status;
        if (oldStatus == newStatus)
            return Result<OrderResponse>.Success(MapToResponse(order));

        order.ChangeStatus(newStatus);

        var changedAt = order.UpdatedAt ?? DateTime.UtcNow;
        _dbContext.OutboxMessages.Add(OutboxMessage.From(
            OrderEventTopology.OrderStatusChangedRoutingKey,
            new OrderStatusChangedEvent(order.Id, order.UserId, oldStatus.ToString(), newStatus.ToString(), changedAt)));

        await _dbContext.SaveChangesAsync();
        _outboxSignal.Notify();

        return Result<OrderResponse>.Success(MapToResponse(order));
    }

    private static OrderResponse MapToResponse(Order order) =>
        new(order.Id, order.UserId, order.Status.ToString(), order.TotalPrice, order.CreatedAt, order.UpdatedAt,
            order.Items.Select(i => new OrderItemResponse(i.ProductId, i.ProductName, i.UnitPrice, i.Quantity)).ToList());
}