using Microsoft.EntityFrameworkCore;
using Modules.Products.Entities;
using Modules.Products.Interfaces;
using Shared.Data;

namespace Modules.Products.Persistence.Repositories;

public class ProductRepository(
    ProductsDbContext context,
    ProductsReadDbContext readContext,
    ReadRouter router) : IProductRepository
{
    private static readonly string[] CatalogScope = [ProductsDbContext.CatalogScope];

    // Pre-compiled query eliminates LINQ expression-tree translation overhead on hot single-product reads
    private static readonly Func<ProductsDbContext, Guid, CancellationToken, Task<Product?>> CompiledGetByIdQuery =
        EF.CompileAsyncQuery((ProductsDbContext db, Guid id, CancellationToken _) =>
            db.Products
                .AsNoTracking()
                .FirstOrDefault(p => p.Id == id));

    // Reads: served by the replica when it has caught up with the latest catalog write, else by the primary.
    public Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        router.ReadAsync<ProductsDbContext, Product?>(
            context,
            readContext,
            (db, ct) => CompiledGetByIdQuery(db, id, ct),
            CatalogScope,
            cancellationToken);

    public Task<ProductPage> GetPageAsync(
        string? category,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        router.ReadAsync<ProductsDbContext, ProductPage>(
            context,
            readContext,
            (db, ct) => QueryPage(db, category, page, pageSize, ct),
            CatalogScope,
            cancellationToken);

    // Read-before-write: always reads from primary so updates never start from a lagging replica.
    public Task<Product?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        CompiledGetByIdQuery(context, id, cancellationToken);

    public async Task AddAsync(Product product, CancellationToken cancellationToken = default)
    {
        NormalizeFields(product);
        context.Products.Add(product);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Product product, CancellationToken cancellationToken = default)
    {
        NormalizeFields(product);
        var entry = context.Products.Update(product);
        entry.Property(p => p.CreatedAt).IsModified = false;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(Product product, CancellationToken cancellationToken = default)
    {
        context.Products.Remove(product);
        await context.SaveChangesAsync(cancellationToken);
    }

    // ---------- Helpers & Queries ----------

    private static void NormalizeFields(Product product)
    {
        product.Name = product.Name.Trim();
        product.Category = product.Category.Trim();
    }

    private static async Task<ProductPage> QueryPage(
        ProductsDbContext db,
        string? category,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (page < 1)
            throw new ArgumentOutOfRangeException(nameof(page), "Page must be at least 1.");

        if (pageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be at least 1.");

        var query = db.Products.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(category))
        {
            var normalized = category.Trim().ToLowerInvariant();
            query = query.Where(p => p.Category.ToLower() == normalized);
        }

        var totalItems = await query.CountAsync(cancellationToken);
        if (totalItems == 0)
            return new ProductPage(new List<Product>(), 0);

        var skip = (page - 1) * pageSize;
        if (skip >= totalItems)
            return new ProductPage(new List<Product>(), totalItems);

        var items = await query
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id) // deterministic tie-breaker prevents duplicate/skipped rows across pages
            .Skip(skip)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new ProductPage(items, totalItems);
    }
}