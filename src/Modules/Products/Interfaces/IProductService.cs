using Shared.Results;
using Modules.Products.Contracts;

namespace Modules.Products.Interfaces;

public interface IProductService
{
    Task<Result<ProductResponse>> CreateProductAsync(CreateProductRequest request);
    Task<Result<ProductResponse>> UpdateProductAsync(Guid id, UpdateProductRequest request);
    Task<Result<ProductResponse>> GetProductAsync(Guid id);
    Task<Result<PaginatedProductResponse>> GetProductsAsync(string? category, int page, int pageSize);
}