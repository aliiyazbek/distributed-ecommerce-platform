using System.Security.Claims;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Modules.Orders.Authorization;
using Modules.Orders.Contracts;
using Modules.Orders.Interfaces;
using Shared.Controllers;
using Shared.Results;

namespace Modules.Orders.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/orders")]
[Authorize]
public class OrdersController(IOrderService orderService, IAuthorizationService authorization) : BaseController
{
    [HttpPost]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> CreateOrder([FromBody] CreateOrderRequest request)
    {
        var result = await orderService.CreateOrderAsync(GetUserId(), GetUserEmail(), request);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetOrder), new { id = result.Value.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpGet]
    public async Task<IActionResult> GetOrders([FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        ToActionResult(await orderService.GetOrdersAsync(User.IsInRole("Admin") ? null : GetUserId(), page, pageSize));

    [HttpGet("{id}")]
    public async Task<IActionResult> GetOrder(Guid id)
    {
        var result = await orderService.GetOrderAsync(id);
        if (!result.IsSuccess) return ToActionResult(result);
        var access = await authorization.AuthorizeAsync(User, result.Value, new OrderOwnerOrAdminRequirement());
        return access.Succeeded ? ToActionResult(result)
            : ToActionResult(Result<OrderResponse>.Failure(Error.Forbidden("You can only view your own orders.")));
    }

    [HttpPatch("{id}/status")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateOrderStatus(Guid id, [FromBody] UpdateOrderStatusRequest request) =>
        ToActionResult(await orderService.UpdateOrderStatusAsync(id, request));

    private Guid GetUserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    // Preserve the customer email in the outbox event for EmailWorker.
    private string GetUserEmail() => User.FindFirstValue(ClaimTypes.Email) ?? User.FindFirstValue("email")!;
}
