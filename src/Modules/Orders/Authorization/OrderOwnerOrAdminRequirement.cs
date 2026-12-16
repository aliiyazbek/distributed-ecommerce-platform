using Microsoft.AspNetCore.Authorization;

namespace Modules.Orders.Authorization;

public sealed class OrderOwnerOrAdminRequirement : IAuthorizationRequirement;
