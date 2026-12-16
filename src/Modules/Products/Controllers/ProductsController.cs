using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Modules.Products.Contracts;
using Modules.Products.Interfaces;
using Shared.Controllers;
using Shared.Http;

namespace Modules.Products.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[Authorize] // Enforces that all endpoints require a valid JWT (Customer or Admin)
public class ProductsController : BaseController
{
    private const int MaxPageSize = 100;
    private const int MaxCategoryLength = 100;

    private readonly IProductService _productService;

    public ProductsController(IProductService productService)
    {
        _productService = productService;
    }

    [HttpPost("CreateProduct")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> CreateProduct([FromForm] CreateProductRequest request)
    {
        var response = await _productService.CreateProductAsync(request);
        var version = RouteData.Values["version"]?.ToString() ?? "1.0";
        return CreatedAtAction(nameof(GetProduct), new { version, id = response.Id }, response);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateProduct(Guid id, [FromForm] UpdateProductRequest request)
    {
        var response = await _productService.UpdateProductAsync(id, request);
        if (response is null)
            return ProblemResponse(StatusCodes.Status404NotFound, "Product not found", $"Product '{id}' was not found.");

        return Ok(response);
    }

    [HttpGet("{id:guid}")]
    [HttpHead("{id:guid}")]
    [ETag] // HTTP caching: ETag + 304 Not Modified
    public async Task<IActionResult> GetProduct(Guid id)
    {
        var response = await _productService.GetProductAsync(id);
        if (response is null)
            return ProblemResponse(StatusCodes.Status404NotFound, "Product not found", $"Product '{id}' was not found.");

        return Ok(response);
    }

    [HttpGet]
    [HttpHead]
    [ETag]
    public async Task<IActionResult> GetProducts(
        [FromQuery] string? category,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10)
    {
        var invalid = ValidateListQuery(category, page, pageSize);
        if (invalid is not null) return invalid;

        var response = await _productService.GetProductsAsync(category, page, pageSize);
        return Ok(response);
    }

    [HttpPost("search")]
    public async Task<IActionResult> SearchProducts(
        [FromForm] string? category,
        [FromForm] int page = 1,
        [FromForm] int pageSize = 10)
    {
        var invalid = ValidateListQuery(category, page, pageSize);
        if (invalid is not null) return invalid;

        var response = await _productService.GetProductsAsync(category, page, pageSize);
        return Ok(response);
    }

    // Bounds the list query: protects the database and inventory service from huge pages,
    // and keeps the number of distinct list cache keys small.
    private IActionResult? ValidateListQuery(string? category, int page, int pageSize)
    {
        if (page < 1)
            return ProblemResponse(StatusCodes.Status400BadRequest, "Invalid pagination", "page must be 1 or greater.");

        if (pageSize < 1 || pageSize > MaxPageSize)
            return ProblemResponse(StatusCodes.Status400BadRequest, "Invalid pagination", $"pageSize must be between 1 and {MaxPageSize}.");

        if (category is { Length: > MaxCategoryLength })
            return ProblemResponse(StatusCodes.Status400BadRequest, "Invalid category", $"category must be at most {MaxCategoryLength} characters.");

        return null;
    }
}