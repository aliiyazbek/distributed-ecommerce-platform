using Shared.Results;
using Modules.Products.Validation;
using Grpc.Core;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Modules.Products.Contracts;
using Modules.Products.Entities;
using Modules.Products.Interfaces;
using Shared.Events;
using Modules.Orders.Integration.Protos;

namespace Modules.Products.Services;

public class ProductService : IProductService
{
    private readonly IProductRepository _repository;
    private readonly IWebHostEnvironment _env;
    private readonly IMediator _mediator;
    private readonly InventoryService.InventoryServiceClient _inventoryClient;

    public ProductService(
        IProductRepository repository,
        IWebHostEnvironment env,
        IMediator mediator,
        InventoryService.InventoryServiceClient inventoryClient)
    {
        _repository = repository;
        _env = env;
        _mediator = mediator;
        _inventoryClient = inventoryClient;
    }

    public async Task<Result<ProductResponse>> CreateProductAsync(CreateProductRequest request)
    {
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
            DeleteImage(product.ImageUrl);
            throw;
        }

        // 2. Initialize stock in the inventory service (2-second deadline)
        var callOptions = new CallOptions().WithDeadline(DateTime.UtcNow.AddMilliseconds(2000));
        try
        {
            var initResponse = await _inventoryClient.InitializeStockAsync(new InitializeRequest
            {
                ProductId = product.Id.ToString(),
                InitialQuantity = request.AvailableQuantity
            }, callOptions);

            if (!initResponse.Success)
            {
                // SAGA ROLLBACK: inventory rejected the stock, remove the product locally
                await _repository.RemoveAsync(product);
                DeleteImage(product.ImageUrl);
                return Result<ProductResponse>.Failure(Error.Conflict("Inventory rejected the initial stock."));
            }
        }
        catch (RpcException)
        {
            // SAGA ROLLBACK: inventory is offline or timed out
            await _repository.RemoveAsync(product);
            DeleteImage(product.ImageUrl);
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
            if (image.Value != null) DeleteImage(image.Value);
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
            if (image.Value != null) DeleteImage(image.Value);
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
        return quantity.IsSuccess ? Result<ProductResponse>.Success(MapToResponse(product, quantity.Value))
            : Result<ProductResponse>.Failure(quantity.Error);
    }

    public async Task<Result<PaginatedProductResponse>> GetProductsAsync(string? category, int page, int pageSize)
    {
        if (page < 1 || pageSize < 1 || pageSize > 100 || (long)(page - 1) * pageSize > int.MaxValue)
            return Result<PaginatedProductResponse>.Failure(Error.Validation("Invalid pagination parameters."));
        if (category is { Length: > 100 })
            return Result<PaginatedProductResponse>.Failure(Error.Validation("category must be at most 100 characters."));
        var result = await _repository.GetPageAsync(category, page, pageSize);

        // Live stock for the whole page in ONE gRPC call (not one call per product: avoids N+1)
        var quantities = await FetchQuantitiesFromInventoryAsync(result.Items.Select(p => p.Id));
        if (!quantities.IsSuccess) return Result<PaginatedProductResponse>.Failure(quantities.Error);
        var items = result.Items
            .Select(p => MapToResponse(p, quantities.Value.GetValueOrDefault(p.Id)))
            .ToList();

        return Result<PaginatedProductResponse>.Success(new PaginatedProductResponse(
            result.TotalItems, page, pageSize,
            (int)Math.Ceiling(result.TotalItems / (double)pageSize),
            items));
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
            File.Delete(path);
            throw;
        }
    }

    private void DeleteImage(string url) => File.Delete(Path.Combine(UploadsFolder, Path.GetFileName(url)));

    private async Task<Result<int>> FetchQuantityFromInventoryAsync(Guid productId)
    {
        try
        {
            var callOptions = new CallOptions().WithDeadline(DateTime.UtcNow.AddMilliseconds(1000));
            var response = await _inventoryClient.CheckQuantityAsync(
                new CheckQuantityRequest { ProductId = productId.ToString() }, callOptions);
            return Result<int>.Success(response.AvailableQuantity);
        }
        catch (RpcException)
        {
            return Result<int>.Failure(Error.Unavailable("The inventory service is unavailable."));
        }
    }

    // Batched version for lists: one round trip for any number of products.
    // Missing stock maps to 0; an unavailable inventory service returns a typed failure.
    private async Task<Result<IReadOnlyDictionary<Guid, int>>> FetchQuantitiesFromInventoryAsync(IEnumerable<Guid> productIds)
    {
        var request = new CheckQuantitiesRequest();
        request.ProductIds.AddRange(productIds.Select(id => id.ToString()));
        if (request.ProductIds.Count == 0) return Result<IReadOnlyDictionary<Guid, int>>.Success(new Dictionary<Guid, int>());

        try
        {
            var callOptions = new CallOptions().WithDeadline(DateTime.UtcNow.AddMilliseconds(1000));
            var response = await _inventoryClient.CheckQuantitiesAsync(request, callOptions);
            return Result<IReadOnlyDictionary<Guid, int>>.Success(response.Items.ToDictionary(i => Guid.Parse(i.ProductId), i => i.AvailableQuantity));
        }
        catch (RpcException)
        {
            return Result<IReadOnlyDictionary<Guid, int>>.Failure(Error.Unavailable("The inventory service is unavailable."));
        }
    }

    private static ProductResponse MapToResponse(Product product, int quantity) =>
        new(product.Id, product.Name, product.Description, product.Price, product.Category,
            quantity, product.ImageUrl, product.CreatedAt);
}