using Grpc.Core;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Modules.Products.Contracts;
using Modules.Products.Entities;
using Modules.Products.Interfaces;
using Modules.Products.Validation;
using Shared.Events;
using Shared.Integration.Inventory.V1;
using Shared.Results;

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

    public async Task<Result<ProductResponse>> CreateProductAsync(CreateProductRequest request)
    {
        if (request.AvailableQuantity < 0)
            return Result<ProductResponse>.Failure(Error.Validation("Initial stock quantity cannot be negative."));

        var image = await SaveImageAsync(request.Image);
        if (!image.IsSuccess) return Result<ProductResponse>.Failure(image.Error);
        if (image.Value == null) return Result<ProductResponse>.Failure(Error.Validation("A product image is required."));

        var product = new Product
        {
            Name = request.Name,
            Description = request.Description,
            Price = request.Price,
            Category = request.Category,
            CreatedAt = DateTime.UtcNow,
            ImageUrl = image.Value
        };

        // 1. Commit to the local database
        try
        {
            await _repository.AddAsync(product);
        }
        catch
        {
            TryDeleteImage(product.ImageUrl);
            throw;
        }

        // 2. Initialize stock in the inventory service (2-second deadline)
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

                await RollbackProductCreationAsync(product, product.ImageUrl);
                return Result<ProductResponse>.Failure(
                    Error.Conflict(string.IsNullOrWhiteSpace(initResponse.Message)
                        ? "Inventory rejected the initial stock."
                        : initResponse.Message));
            }
        }
        catch (RpcException ex)
        {
            _logger.LogError(
                ex,
                "Inventory InitializeStock RPC failed for product {ProductId} with status {StatusCode}; rolling back product",
                product.Id, ex.StatusCode);

            await RollbackProductCreationAsync(product, product.ImageUrl);
            return Result<ProductResponse>.Failure(Error.Unavailable("Inventory service unavailable. Product creation aborted."));
        }

        // 3. Notify other modules
        await _mediator.Publish(new ProductCreatedIntegrationEvent(product.Id, product.Name, product.Category, product.Price));

        return Result<ProductResponse>.Success(MapToResponse(product, request.AvailableQuantity));
    }

    public async Task<Result<ProductResponse>> UpdateProductAsync(Guid id, UpdateProductRequest request)
    {
        var product = await _repository.GetByIdForUpdateAsync(id);
        if (product == null) return Result<ProductResponse>.Failure(Error.NotFound("Product not found."));

        var image = await SaveImageAsync(request.Image);
        if (!image.IsSuccess) return Result<ProductResponse>.Failure(image.Error);

        var quantity = await FetchQuantityFromInventoryAsync(id);
        if (!quantity.IsSuccess)
        {
            TryDeleteImage(image.Value);
            return Result<ProductResponse>.Failure(quantity.Error);
        }

        product.Name = request.Name;
        product.Description = request.Description;
        product.Price = request.Price;
        product.Category = request.Category;

        if (image.Value != null) product.ImageUrl = image.Value;

        try
        {
            await _repository.UpdateAsync(product);
        }
        catch
        {
            TryDeleteImage(image.Value);
            throw;
        }

        return Result<ProductResponse>.Success(MapToResponse(product, quantity.Value));
    }

    public async Task<Result<ProductResponse>> GetProductAsync(Guid id)
    {
        var product = await _repository.GetByIdAsync(id);
        if (product == null) return Result<ProductResponse>.Failure(Error.NotFound("Product not found."));

        // Stock is never cached: always read live from the inventory service
        var quantity = await FetchQuantityFromInventoryAsync(id);
        return quantity.IsSuccess
            ? Result<ProductResponse>.Success(MapToResponse(product, quantity.Value))
            : Result<ProductResponse>.Failure(quantity.Error);
    }

    public async Task<Result<PaginatedProductResponse>> GetProductsAsync(string? category, int page, int pageSize)
    {
        if (page < 1 || pageSize < 1 || pageSize > 100 || (long)(page - 1) * pageSize > int.MaxValue)
            return Result<PaginatedProductResponse>.Failure(Error.Validation("Invalid pagination parameters."));
        if (category is { Length: > 100 })
            return Result<PaginatedProductResponse>.Failure(Error.Validation("category must be at most 100 characters."));

        var result = await _repository.GetPageAsync(category, page, pageSize);

        // Live stock for the whole page in ONE gRPC call (avoids N+1)
        var quantities = await FetchQuantitiesFromInventoryAsync(result.Items.Select(p => p.Id));
        if (!quantities.IsSuccess) return Result<PaginatedProductResponse>.Failure(quantities.Error);

        var items = result.Items
            .Select(p => MapToResponse(p, quantities.Value.GetValueOrDefault(p.Id)))
            .ToList();

        var totalPages = result.TotalItems == 0
            ? 0
            : (int)Math.Ceiling(result.TotalItems / (double)pageSize);

        return Result<PaginatedProductResponse>.Success(new PaginatedProductResponse(
            result.TotalItems, page, pageSize, totalPages, items));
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

    private string UploadsFolder => Path.Combine(_env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"), "images");

    // Validate again at the persistence boundary, even for callers outside MVC.
    private async Task<Result<string?>> SaveImageAsync(IFormFile? image)
    {
        if (image == null) return Result<string?>.Success(null);
        if (!ProductImage.IsValid(image)) return Result<string?>.Failure(Error.Validation(ProductImage.ValidationMessage));
        Directory.CreateDirectory(UploadsFolder);
        var fileName = $"{Guid.NewGuid()}{Path.GetExtension(image.FileName).ToLowerInvariant()}";
        var path = Path.Combine(UploadsFolder, fileName);
        try
        {
            await using var source = image.OpenReadStream();
            await using (var target = new FileStream(path, FileMode.CreateNew))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    total += read;
                    if (total > ProductImage.MaxBytes || total > image.Length)
                    {
                        await target.DisposeAsync();
                        File.Delete(path);
                        return Result<string?>.Failure(Error.Validation(ProductImage.ValidationMessage));
                    }
                    await target.WriteAsync(buffer.AsMemory(0, read));
                }
                if (total != image.Length)
                {
                    await target.DisposeAsync();
                    File.Delete(path);
                    return Result<string?>.Failure(Error.Validation(ProductImage.ValidationMessage));
                }
            }
            return Result<string?>.Success($"/images/{fileName}");
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            throw;
        }
    }

    private void TryDeleteImage(string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl)) return;

        try
        {
            var fullPath = Path.Combine(UploadsFolder, Path.GetFileName(imageUrl));
            if (File.Exists(fullPath))
                File.Delete(fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean up uploaded image {ImageUrl}", imageUrl);
        }
    }

    private async Task<Result<int>> FetchQuantityFromInventoryAsync(Guid productId)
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
                return Result<int>.Success(0);
            }

            return Result<int>.Success(response.Item.AvailableQuantity);
        }
        catch (RpcException ex)
        {
            _logger.LogWarning(
                ex,
                "Inventory CheckQuantity failed for product {ProductId} with status {StatusCode}",
                productId, ex.StatusCode);
            return Result<int>.Failure(Error.Unavailable("The inventory service is unavailable."));
        }
    }

    // Batched version for lists: one round trip for any number of products.
    // Missing stock maps to 0; an unavailable inventory service returns a typed failure.
    private async Task<Result<IReadOnlyDictionary<Guid, int>>> FetchQuantitiesFromInventoryAsync(IEnumerable<Guid> productIds)
    {
        var uniqueIds = productIds.Distinct().Select(id => id.ToString()).ToList();
        if (uniqueIds.Count == 0)
            return Result<IReadOnlyDictionary<Guid, int>>.Success(new Dictionary<Guid, int>());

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

            return Result<IReadOnlyDictionary<Guid, int>>.Success(quantities);
        }
        catch (RpcException ex)
        {
            _logger.LogWarning(
                ex,
                "Inventory CheckQuantities failed for {Count} products with status {StatusCode}",
                uniqueIds.Count, ex.StatusCode);
            return Result<IReadOnlyDictionary<Guid, int>>.Failure(Error.Unavailable("The inventory service is unavailable."));
        }
    }

    private static ProductResponse MapToResponse(Product product, int quantity) =>
        new(product.Id, product.Name, product.Description, product.Price, product.Category,
            quantity, product.ImageUrl, product.CreatedAt);
}