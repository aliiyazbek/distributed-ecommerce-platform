using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Messaging;
using Shared.Observability;

namespace Modules.Notifications.Realtime;

public sealed class OrderEventsConsumer(
    IHubContext<OrdersHub> ordersHub,
    IHubContext<AdminOrdersHub> adminHub,
    IOptions<RabbitMqOptions> rabbitMq,
    ILogger<OrderEventsConsumer> logger) : BackgroundService
{
    private const string Queue = "realtime.order-events";
    private const ushort PrefetchCount = 32;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retryDelay = InitialRetryDelay;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken, () => retryDelay = InitialRetryDelay);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Graceful host shutdown: do not let OperationCanceledException trigger StopHost fatal logs.
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Real-time consumer disconnected or could not start; retrying in {Delay}", retryDelay);

                try
                {
                    await Task.Delay(retryDelay, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                retryDelay = TimeSpan.FromSeconds(Math.Min(retryDelay.TotalSeconds * 2, MaxRetryDelay.TotalSeconds));
            }
        }
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken, Action onConnected)
    {
        var factory = rabbitMq.Value.CreateConnectionFactory("api-realtime");
        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: PrefetchCount, global: false, cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            OrderEventTopology.Exchange,
            ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            Queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            Queue,
            OrderEventTopology.Exchange,
            OrderEventTopology.OrderCreatedRoutingKey,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            Queue,
            OrderEventTopology.Exchange,
            OrderEventTopology.OrderStatusChangedRoutingKey,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, message) => HandleAsync(channel, message, stoppingToken);
        await channel.BasicConsumeAsync(Queue, autoAck: false, consumer, stoppingToken);

        onConnected();
        logger.LogInformation("Real-time order events consumer started on queue {Queue}", Queue);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs message, CancellationToken stoppingToken)
    {
        using var correlation = Correlation.Begin(message.BasicProperties.CorrelationId);
        try
        {
            var pushed = message.RoutingKey switch
            {
                OrderEventTopology.OrderCreatedRoutingKey => await PushNewOrderAsync(message.Body, stoppingToken),
                OrderEventTopology.OrderStatusChangedRoutingKey => await PushStatusChangeAsync(message.Body, stoppingToken),
                _ => false
            };

            if (pushed)
            {
                if (channel.IsOpen)
                    await channel.BasicAckAsync(message.DeliveryTag, multiple: false, cancellationToken: stoppingToken);

                logger.LogInformation(
                    "Pushed {RoutingKey} message {MessageId} to SignalR clients",
                    message.RoutingKey,
                    message.BasicProperties.MessageId);
                return;
            }

            logger.LogWarning("Dropped malformed order event {MessageId}", message.BasicProperties.MessageId);
            if (channel.IsOpen)
                await channel.BasicRejectAsync(message.DeliveryTag, requeue: false, cancellationToken: stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down; leave unacked so RabbitMQ redelivers to another instance.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not push order event {MessageId}", message.BasicProperties.MessageId);
            await TryNackAsync(channel, message.DeliveryTag, requeue: !message.Redelivered);
        }
    }

    private async Task TryNackAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        if (!channel.IsOpen) return;

        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: requeue);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "BasicNack failed on closing channel for delivery {DeliveryTag}", deliveryTag);
        }
    }

    private async Task<bool> PushNewOrderAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        var order = Read<OrderCreatedEvent>(body);
        if (order is null || order.OrderId == Guid.Empty || order.Items is null)
            return false;

        await adminHub.Clients.All.SendAsync(
            "OrderCreated",
            new { Id = order.OrderId, order.UserId, Status = "Pending", order.TotalPrice, order.CreatedAt, order.Items },
            cancellationToken);
        return true;
    }

    private async Task<bool> PushStatusChangeAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        var change = Read<OrderStatusChangedEvent>(body);
        if (change is null || change.UserId == Guid.Empty || string.IsNullOrWhiteSpace(change.NewStatus))
            return false;

        await ordersHub.Clients.User(change.UserId.ToString()).SendAsync(
            "OrderStatusChanged",
            new { change.OrderId, Status = change.NewStatus, change.ChangedAt },
            cancellationToken);
        return true;
    }

    private static T? Read<T>(ReadOnlyMemory<byte> body) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body.Span, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}