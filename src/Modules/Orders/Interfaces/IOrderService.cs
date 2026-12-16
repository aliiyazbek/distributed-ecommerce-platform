using Shared.Results;
using Modules.Orders.Contracts;

namespace Modules.Orders.Interfaces;

public interface IOrderService
{
    Task<Result<OrderResponse>> GetOrderAsync(Guid orderId);
    Task<Result<PaginatedOrdersResponse>> GetOrdersAsync(Guid? userId, int page = 1, int pageSize = 20);
    Task<Result<OrderResponse>> CreateOrderAsync(Guid userId, string customerEmail, CreateOrderRequest request);
    Task<Result<OrderResponse>> UpdateOrderStatusAsync(Guid orderId, UpdateOrderStatusRequest request);
}
