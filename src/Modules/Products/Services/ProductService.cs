using Grpc.Core;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Modules.Products.Contracts;
using Modules.Products.Entities;
using Modules.Products.Interfaces;
using Shared.Events;
using Shared.Integration.Inventory.V1;

namespace Modules.Products.Services;

public class ProductService : IProductService
{
    private static readonly TimeSpan InitializeStockTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StockReadTimeout = TimeSpan.FromSeconds(1);

    private readonly IProductRepository _repository;
    private readonly IWebHostEnvironment _env;
    private readonly IMediator _mediator;
    private readonly InventoryService.InventoryServiceClient _inventoryClient;
    private readonly ILogger<ProductService> _logger;

    public ProductService(
        IProductRepository repository,
        IWebHostEnvironment env,
        IMediator mediator,
        InventoryService.InventoryServiceClient inventoryClient,
        ILogger<ProductService> logger)
    {
        _repository = repository;
        _env = env;
        _mediator = mediator;
        _inventoryClient = inventoryClient;
        _logger = logger;
    }

    public async Task<ProductResponse> CreateProductAsync(CreateProductRequest request)
    {
        if (request.AvailableQuantity < 0)
            throw new ArgumentOutOfRangeException(
                nameof(request.AvailableQuantity),
                "Initial stock quantity cannot be negative.");

        var uploadedImageUrl = await SaveImageAsync(request.Image);

        var product = new Product
        {
            Name = request.Name,
            Description = request.Description,
            Price = request.Price,
            Category = request.Category,
            CreatedAt = DateTime.UtcNow,
            ImageUrl = uploadedImageUrl ?? string.Empty
        };

        // 1. Commit product to the local catalog database
        try
        {
            await _repository.AddAsync(product);
        }
        catch
        {
            TryDeleteImage(uploadedImageUrl);
            throw;
        }

        // 2. Initialize stock in the standalone inventory service (2-second deadline)
        try
        {
            var initResponse = await _inventoryClient.InitializeStockAsync(
                new InitializeStockRequest
                {
                    ProductId = product.Id.ToString(),
                    InitialQuantity = request.AvailableQuantity
                },
                deadline: DateTime.UtcNow.Add(InitializeStockTimeout));

            if (!initResponse.Success)
            {
                _logger.LogWarning(
                    "Inventory rejected stock initialization for product {ProductId} (Status={Status}, Message={Message}); rolling back product",
                    product.Id, initResponse.Status, initResponse.Message);

                await RollbackProductCreationAsync(product, uploadedImageUrl);
                throw new InvalidOperationException($"Failed to initialize inventory: {initResponse.Message}");
            }
        }
        catch (RpcException ex)
        {
            _logger.LogError(
                ex,
                "Inventory InitializeStock RPC failed for product {ProductId} with status {StatusCode}; rolling back product",
                product.Id, ex.StatusCode);

            await RollbackProductCreationAsync(product, uploadedImageUrl);
            throw new InvalidOperationException(
                $"Inventory service unavailable. Product creation aborted. Status: {ex.StatusCode}", ex);
        }

        // 3. Notify other modules
        await _mediator.Publish(new ProductCreatedIntegrationEvent(
            product.Id, product.Name, product.Category, product.Price));

        return MapToResponse(product, request.AvailableQuantity);
    }

    public async Task<ProductResponse?> UpdateProductAsync(Guid id, UpdateProductRequest request)
    {
        var product = await _repository.GetByIdForUpdateAsync(id);
        if (product is null) return null;

        product.Name = request.Name;
        product.Description = request.Description;
        product.Price = request.Price;
        product.Category = request.Category;

        var newImageUrl = await SaveImageAsync(request.Image);
        if (newImageUrl is not null)
            product.ImageUrl = newImageUrl;

        try
        {
            await _repository.UpdateAsync(product);
        }
        catch
        {
            TryDeleteImage(newImageUrl);
            throw;
        }

        return MapToResponse(product, await FetchQuantityFromInventoryAsync(id));
    }

    public async Task<ProductResponse?> GetProductAsync(Guid id)
    {
        var product = await _repository.GetByIdAsync(id);
        if (product is null) return null;

        // Stock is never cached: always read live from the inventory service
        return MapToResponse(product, await FetchQuantityFromInventoryAsync(id));
    }

    public async Task<PaginatedProductResponse> GetProductsAsync(string? category, int page, int pageSize)
    {
        if (page < 1)
            throw new ArgumentOutOfRangeException(nameof(page), "Page must be at least 1.");

        if (pageSize < 1 || pageSize > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        var result = await _repository.GetPageAsync(category, page, pageSize);

        // Live stock for the whole page in ONE gRPC call (avoids N+1)
        var quantities = await FetchQuantitiesFromInventoryAsync(result.Items.Select(p => p.Id));
        var items = result.Items
            .Select(p => MapToResponse(p, quantities.GetValueOrDefault(p.Id)))
            .ToList();

        var totalPages = result.TotalItems == 0
            ? 0
            : (int)Math.Ceiling(result.TotalItems / (double)pageSize);

        return new PaginatedProductResponse(result.TotalItems, page, pageSize, totalPages, items);
    }

    private async Task RollbackProductCreationAsync(Product product, string? uploadedImageUrl)
    {
        try
        {
            await _repository.RemoveAsync(product);
        }
        catch (Exception rollbackEx)
        {
            _logger.LogCritical(
                rollbackEx,
                "COMPENSATION_FAILED: Could not remove product {ProductId} after inventory initialization failure",
                product.Id);
        }

        TryDeleteImage(uploadedImageUrl);
    }

    // Saves an uploaded image to wwwroot/images and returns its public URL, or null if there is no image
    private async Task<string?> SaveImageAsync(IFormFile? image)
    {
        if (image is null || image.Length == 0) return null;

        var uploadsFolder = GetUploadsFolder();
        Directory.CreateDirectory(uploadsFolder);

        var safeFileName = Path.GetFileName(image.FileName);
        var uniqueFileName = $"{Guid.NewGuid()}_{safeFileName}";
        var fullPath = Path.Combine(uploadsFolder, uniqueFileName);

        await using var fileStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await image.CopyToAsync(fileStream);

        return $"/images/{uniqueFileName}";
    }

    private void TryDeleteImage(string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl)) return;

        try
        {
            var fileName = Path.GetFileName(imageUrl);
            var fullPath = Path.Combine(GetUploadsFolder(), fileName);
            if (File.Exists(fullPath))
                File.Delete(fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean up uploaded image {ImageUrl}", imageUrl);
        }
    }

    private string GetUploadsFolder()
    {
        var webRoot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        return Path.Combine(webRoot, "images");
    }

    private async Task<int> FetchQuantityFromInventoryAsync(Guid productId)
    {
        try
        {
            var response = await _inventoryClient.CheckQuantityAsync(
                new CheckQuantityRequest { ProductId = productId.ToString() },
                deadline: DateTime.UtcNow.Add(StockReadTimeout));

            if (response.Item is null || !response.Item.Exists)
            {
                _logger.LogWarning(
                    "Product {ProductId} has no stock row in inventory service; returning 0",
                    productId);
                return 0;
            }

            return response.Item.AvailableQuantity;
        }
        catch (RpcException ex)
        {
            // Graceful degradation: log the outage and return 0 instead of failing the product page
            _logger.LogWarning(
                ex,
                "Inventory CheckQuantity failed for product {ProductId} with status {StatusCode}; defaulting to 0",
                productId, ex.StatusCode);
            return 0;
        }
    }

    // Batched version for lists: one round trip for any number of products.
    // Missing products (or inventory downtime) default to 0.
    private async Task<IReadOnlyDictionary<Guid, int>> FetchQuantitiesFromInventoryAsync(IEnumerable<Guid> productIds)
    {
        var uniqueIds = productIds.Distinct().Select(id => id.ToString()).ToList();
        if (uniqueIds.Count == 0)
            return new Dictionary<Guid, int>();

        var request = new CheckQuantitiesRequest();
        request.ProductIds.AddRange(uniqueIds);

        try
        {
            var response = await _inventoryClient.CheckQuantitiesAsync(
                request,
                deadline: DateTime.UtcNow.Add(StockReadTimeout));

            var quantities = new Dictionary<Guid, int>(response.Items.Count);
            var missingCount = 0;

            foreach (var item in response.Items)
            {
                if (!Guid.TryParse(item.ProductId, out var parsedId))
                    continue;

                if (!item.Exists)
                    missingCount++;

                quantities[parsedId] = item.AvailableQuantity;
            }

            if (missingCount > 0)
            {
                _logger.LogWarning(
                    "{MissingCount} of {RequestedCount} products had no stock row in inventory service",
                    missingCount, uniqueIds.Count);
            }

            return quantities;
        }
        catch (RpcException ex)
        {
            _logger.LogWarning(
                ex,
                "Inventory CheckQuantities failed for {Count} products with status {StatusCode}; defaulting to 0",
                uniqueIds.Count, ex.StatusCode);
            return new Dictionary<Guid, int>();
        }
    }

    private static ProductResponse MapToResponse(Product product, int quantity) =>
        new(product.Id, product.Name, product.Description, product.Price, product.Category,
            quantity, product.ImageUrl, product.CreatedAt);
}