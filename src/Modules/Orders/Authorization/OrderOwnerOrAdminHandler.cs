using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Modules.Orders.Contracts;

namespace Modules.Orders.Authorization;

public sealed class OrderOwnerOrAdminHandler : AuthorizationHandler<OrderOwnerOrAdminRequirement, OrderResponse>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context,
        OrderOwnerOrAdminRequirement requirement, OrderResponse resource)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            (context.User.IsInRole("Admin") ||
             (Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) && userId == resource.UserId)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
