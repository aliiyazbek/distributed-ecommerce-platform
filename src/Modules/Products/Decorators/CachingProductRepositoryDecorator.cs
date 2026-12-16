using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Modules.Products.Caching;
using Modules.Products.Entities;
using Modules.Products.Interfaces;
using Shared.Caching;

namespace Modules.Products.Decorators;

// Cache-aside over Redis for product catalog data (Requirement 3).
// Reads: try Redis, fall back to the inner repository, then store with jittered TTL.
// Writes: commit to primary DB first, then invalidate product key and rotate list version concurrently.
// Stock is never cached here; live quantity is fetched by ProductService.
public sealed class CachingProductRepositoryDecorator : IProductRepository
{
    private const string ListVersionKey = "products:list:version";
    private const double TtlJitterFactor = 0.15; // +/- 15% jitter prevents synchronized stampedes
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IProductRepository _inner;
    private readonly IDistributedCache _cache;
    private readonly CacheStatus _status;
    private readonly CacheCircuitBreaker _breaker;
    private readonly ProductCacheOptions _options;
    private readonly ILogger<CachingProductRepositoryDecorator> _logger;

    public CachingProductRepositoryDecorator(
        IProductRepository inner,
        IDistributedCache cache,
        CacheStatus status,
        CacheCircuitBreaker breaker,
        IOptions<ProductCacheOptions> options,
        ILogger<CachingProductRepositoryDecorator> logger)
    {
        _inner = inner;
        _cache = cache;
        _status = status;
        _breaker = breaker;
        _options = options.Value;
        _logger = logger;
    }

    // ---------- Reads ----------

    public async Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var key = ProductKey(id);

        var cached = await TryGetAsync<Product>(key, cancellationToken);
        if (cached is not null) return cached;

        var product = await _inner.GetByIdAsync(id, cancellationToken);
        if (product is not null && _options.ProductTtlSeconds > 0)
        {
            await TrySetAsync(
                key,
                product,
                WithJitter(TimeSpan.FromSeconds(_options.ProductTtlSeconds)),
                cancellationToken);
        }

        return product;
    }

    public async Task<ProductPage> GetPageAsync(
        string? category,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var key = await TryGetPageKeyAsync(category, page, pageSize, cancellationToken);

        if (key is not null)
        {
            var cached = await TryGetAsync<ProductPage>(key, cancellationToken);
            if (cached is not null) return cached;
        }

        var result = await _inner.GetPageAsync(category, page, pageSize, cancellationToken);

        if (key is not null && _options.ProductListTtlSeconds > 0)
        {
            await TrySetAsync(
                key,
                result,
                WithJitter(TimeSpan.FromSeconds(_options.ProductListTtlSeconds)),
                cancellationToken);
        }

        return result;
    }

    // Read-before-write: deliberately NOT cached, it must see the primary's current row.
    public Task<Product?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        _inner.GetByIdForUpdateAsync(id, cancellationToken);

    // ---------- Writes: commit first, then invalidate ----------

    public async Task AddAsync(Product product, CancellationToken cancellationToken = default)
    {
        await _inner.AddAsync(product, cancellationToken);
        await InvalidateAsync(product.Id, includeSingleProductKey: false);
    }

    public async Task UpdateAsync(Product product, CancellationToken cancellationToken = default)
    {
        await _inner.UpdateAsync(product, cancellationToken);
        await InvalidateAsync(product.Id, includeSingleProductKey: true);
    }

    public async Task RemoveAsync(Product product, CancellationToken cancellationToken = default)
    {
        await _inner.RemoveAsync(product, cancellationToken);
        await InvalidateAsync(product.Id, includeSingleProductKey: true);
    }

    // ---------- Helpers ----------

    private static string ProductKey(Guid id) => $"product:{id:N}";

    private static TimeSpan WithJitter(TimeSpan baseTtl)
    {
        var factor = 1.0 + ((Random.Shared.NextDouble() * 2.0) - 1.0) * TtlJitterFactor;
        var seconds = Math.Max(1.0, baseTtl.TotalSeconds * factor);
        return TimeSpan.FromSeconds(seconds);
    }

    // List keys include a version token; escaping category prevents ':' delimiter collisions.
    private async Task<string?> TryGetPageKeyAsync(
        string? category,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (_breaker.IsOpen)
        {
            _status.Record(CacheOutcome.Bypass);
            return null;
        }

        try
        {
            var version = await _cache.GetStringAsync(ListVersionKey, cancellationToken) ?? "0";
            var categoryPart = string.IsNullOrWhiteSpace(category)
                ? "all"
                : Uri.EscapeDataString(category.Trim().ToLowerInvariant());

            return $"products:list:{version}:{categoryPart}:{page}:{pageSize}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            OnRedisFailure(ex, ListVersionKey);
            return null;
        }
    }

    private async Task<T?> TryGetAsync<T>(string key, CancellationToken cancellationToken) where T : class
    {
        if (_breaker.IsOpen)
        {
            _status.Record(CacheOutcome.Bypass);
            return null;
        }

        byte[]? bytes;
        try
        {
            bytes = await _cache.GetAsync(key, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            OnRedisFailure(ex, key);
            return null;
        }

        if (bytes is null)
        {
            _status.Record(CacheOutcome.Miss);
            return null;
        }

        try
        {
            var value = JsonSerializer.Deserialize<T>(bytes, Json);
            if (value is null)
            {
                _status.Record(CacheOutcome.Miss);
                return null;
            }

            _status.Record(CacheOutcome.Hit);
            return value;
        }
        catch (JsonException ex)
        {
            // Bad payload in Redis is NOT a Redis outage; evict the entry without tripping the circuit breaker.
            _status.Record(CacheOutcome.Miss);
            _logger.LogWarning(ex, "Corrupt cache entry for key {Key}; evicting and falling back to DB", key);
            _ = TryRemoveSilentlyAsync(key);
            return null;
        }
    }

    private async Task TrySetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken)
    {
        if (_breaker.IsOpen || ttl <= TimeSpan.Zero) return;

        try
        {
            await _cache.SetAsync(
                key,
                JsonSerializer.SerializeToUtf8Bytes(value, Json),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            OnRedisFailure(ex, key);
        }
    }

    // Always attempted even when the breaker is open and never cancelled:
    // the database has already changed, so both operations run concurrently and independently.
    private async Task InvalidateAsync(Guid productId, bool includeSingleProductKey)
    {
        var rotateVersionTask = RotateListVersionAsync(productId);

        if (!includeSingleProductKey)
        {
            await rotateVersionTask;
            return;
        }

        var removeProductTask = RemoveProductKeyAsync(productId);
        await Task.WhenAll(removeProductTask, rotateVersionTask);
    }

    private async Task RemoveProductKeyAsync(Guid productId)
    {
        try
        {
            await _cache.RemoveAsync(ProductKey(productId));
        }
        catch (Exception ex)
        {
            _breaker.ReportFailure();
            _logger.LogWarning(ex, "Failed to remove product cache key for {ProductId}", productId);
        }
    }

    private async Task RotateListVersionAsync(Guid productId)
    {
        try
        {
            await _cache.SetStringAsync(
                ListVersionKey,
                Guid.NewGuid().ToString("N"),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1) });
        }
        catch (Exception ex)
        {
            _breaker.ReportFailure();
            _logger.LogWarning(ex, "Failed to rotate list cache version after write to {ProductId}", productId);
        }
    }

    private async Task TryRemoveSilentlyAsync(string key)
    {
        try
        {
            await _cache.RemoveAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Best-effort eviction of corrupt key {Key} failed", key);
        }
    }

    private void OnRedisFailure(Exception ex, string key)
    {
        _status.Record(CacheOutcome.Bypass);
        _breaker.ReportFailure();
        _logger.LogWarning(ex, "Redis unavailable (key {Key}); reading from the database", key);
    }
}