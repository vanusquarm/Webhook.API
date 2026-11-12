using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Webhooks.API.Events;

public class RabbitMqEventBus(
    IConnectionFactory connectionFactory,
    ILogger<RabbitMqEventBus> logger) : IEventBus
{
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly Dictionary<string, Func<object, CancellationToken, Task>> _handlers = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task PublishAsync(string eventType, object eventData, CancellationToken ct = default)
    {
        await EnsureConnectionAsync(ct);
        var json = JsonSerializer.Serialize(eventData, JsonOptions);
        await _channel!.BasicPublishAsync(
            Topology.Exchange,
            eventType,
            JsonSerializer.SerializeToUtf8Bytes(eventData, JsonOptions),
            cancellationToken: ct);
        logger.LogDebug("Published event {EventType}", eventType);
    }

    public async Task SubscribeAsync<TEvent>(string eventType, Func<TEvent, CancellationToken, Task> handler, CancellationToken ct = default)
    {
        _handlers[eventType] = async (data, token) =>
        {
            if (data is TEvent typedData)
            {
                await handler(typedData, token);
            }
        };
        logger.LogInformation("Subscribed to event type: {EventType}", eventType);
    }

    public async Task SubscribeAsyncWithHandlerAsync<TEvent>(string eventType, IEventHandler<TEvent> handler, CancellationToken ct = default)
        where TEvent : class
    {
        _handlers[eventType] = async (data, token) =>
        {
            if (data is TEvent typedData)
            {
                await handler.HandleAsync(typedData, token);
            }
        };
        logger.LogInformation("Subscribed to event type: {EventType} with handler {HandlerType}", 
            eventType, typeof(TEvent).Name);
    }

    public async Task StartAsync(CancellationToken ct)
    {
        await EnsureConnectionAsync(ct);
        await Topology.DeclareAsync(_channel!, ct);

        var consumer = new AsyncEventingBasicConsumer(_channel!);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var eventType = ea.RoutingKey;
                if (_handlers.TryGetValue(eventType, out var handler))
                {
                    var eventData = JsonSerializer.Deserialize<object>(ea.Body.Span, JsonOptions);
                    if (eventData != null)
                    {
                        await handler(eventData, ct);
                    }
                }
                await _channel!.BasicAckAsync(ea.DeliveryTag, false, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error processing event from {RoutingKey}", ea.RoutingKey);
                await _channel!.BasicNackAsync(ea.DeliveryTag, false, requeue: true, ct);
            }
        };

        await _channel!.BasicConsumeAsync(Topology.Queue, autoAck: false, consumer, cancellationToken: ct);
        logger.LogInformation("Event bus started, listening on {Queue}", Topology.Queue);
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (_channel != null)
        {
            await _channel.CloseAsync(cancellationToken: ct);
        }
        if (_connection != null)
        {
            await _connection.CloseAsync(cancellationToken: ct);
        }
    }

    private async Task EnsureConnectionAsync(CancellationToken ct)
    {
        if (_connection != null && _connection.IsOpen && _channel != null && _channel.IsOpen)
        {
            return;
        }

        _connection = await connectionFactory.CreateConnectionAsync(ct);
        _channel = await _connection.CreateChannelAsync(cancellationToken: ct);
        logger.LogInformation("RabbitMQ connection established");
    }
}
