using Shared.Results;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Modules.Orders.Contracts;
using Modules.Orders.Interfaces;

namespace Modules.Orders.Decorators;

public class LoggingOrderServiceDecorator : IOrderService
{
    private readonly IOrderService _innerService;
    private readonly ILogger<LoggingOrderServiceDecorator> _logger;

    public LoggingOrderServiceDecorator(
        IOrderService innerService,
        ILogger<LoggingOrderServiceDecorator> logger)
    {
        _innerService = innerService;
        _logger = logger;
    }

    public async Task<Result<OrderResponse>> CreateOrderAsync(Guid userId, string customerEmail, CreateOrderRequest request)
    {
        _logger.LogInformation("Creating order for user {UserId} with {ItemCount} items", userId, request.Items.Count);
        var stopwatch = Stopwatch.StartNew();

        var result = await _innerService.CreateOrderAsync(userId, customerEmail, request);

        stopwatch.Stop();

        if (result.IsSuccess)
            _logger.LogInformation("Created order {OrderId} for user {UserId} in {ElapsedMilliseconds}ms", result.Value.Id, userId, stopwatch.ElapsedMilliseconds);
        else
            _logger.LogWarning("Failed to create order for user {UserId}. Reason: {Error}", userId, result.Error.Detail);

        return result;
    }

    public async Task<Result<OrderResponse>> GetOrderAsync(Guid orderId)
    {
        _logger.LogInformation("Fetching order {OrderId}", orderId);
        return await _innerService.GetOrderAsync(orderId);
    }

    public async Task<Result<PaginatedOrdersResponse>> GetOrdersAsync(Guid? userId, int page = 1, int pageSize = 20)
    {
        _logger.LogInformation("Fetching orders for {UserId}, Page: {Page}, PageSize: {PageSize}",
            userId?.ToString() ?? "all users", page, pageSize);
        return await _innerService.GetOrdersAsync(userId, page, pageSize);
    }

    public async Task<Result<OrderResponse>> UpdateOrderStatusAsync(Guid orderId, UpdateOrderStatusRequest request)
    {
        _logger.LogInformation("Changing status of order {OrderId} to {Status}", orderId, request.Status);

        var result = await _innerService.UpdateOrderStatusAsync(orderId, request);

        if (!result.IsSuccess)
            _logger.LogWarning("Failed to change status of order {OrderId}. Reason: {Error}", orderId, result.Error.Detail);

        return result;
    }
}
