using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Webhooks.API.Infrastructure;

namespace Webhooks.API.Services;

public interface IEventPublisher
{
    Task PublishAsync(string key, string value, CancellationToken ct = default);
}

public sealed class KafkaEventPublisher(IProducer<string, string> producer, IConfiguration configuration) : IEventPublisher
{
    public async Task PublishAsync(string key, string value, CancellationToken ct = default)
    {
        var topic = configuration["Kafka:EventTopic"] ?? "webhook-events";
        await producer.ProduceAsync(topic, new Message<string, string> { Key = key, Value = value }, ct);
    }
}

public sealed class RabbitMqEventPublisher(IConfiguration configuration) : IEventPublisher, IAsyncDisposable
{
    private IConnection? connection;
    private IChannel? channel;

    public async Task PublishAsync(string key, string value, CancellationToken ct = default)
    {
        await EnsureChannelAsync(ct);

        var section = configuration.GetSection("RabbitMQ");
        var exchange = section["Exchange"] ?? "webhook-events";
        await channel!.ExchangeDeclareAsync(exchange, ExchangeType.Topic, true, false, null, false, ct);

        var properties = new BasicProperties
        {
            Persistent = true,
            MessageId = key,
            ContentType = "application/json"
        };
        await channel!.BasicPublishAsync(
            exchange,
            key,
            true,
            properties,
            Encoding.UTF8.GetBytes(value),
            ct);
    }

    private async Task EnsureChannelAsync(CancellationToken ct)
    {
        if (channel != null)
            return;

        var section = configuration.GetSection("RabbitMQ");
        var factory = new ConnectionFactory
        {
            HostName = section["Host"] ?? "localhost",
            Port = section.GetValue("Port", 5672),
            VirtualHost = section["VirtualHost"] ?? "/",
            UserName = section["UserName"] ?? "guest",
            Password = section["Password"] ?? "guest"
        };

        if (section.GetValue("UseTls", false))
        {
            factory.Ssl = new SslOption
            {
                Enabled = true,
                ServerName = factory.HostName
            };
        }

        connection = await factory.CreateConnectionAsync(ct);
        channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: false, publisherConfirmationTrackingEnabled: false),
            ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (channel != null)
            await channel.DisposeAsync();
        if (connection != null)
            await connection.DisposeAsync();
    }
}

public sealed class BrokerOutboxPublisher(
    IServiceScopeFactory scopeFactory,
    IEventPublisher publisher,
    ILogger<BrokerOutboxPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<WebhooksContext>();

                var unpublished = await context.WebhookEventOutbox
                    .Where(e => e.PublishedAt == null)
                    .OrderBy(e => e.CreatedAt)
                    .Take(500)
                    .ToListAsync(ct);

                foreach (var paymentEvent in unpublished)
                {
                    var envelope = new
                    {
                        paymentEventId = paymentEvent.PaymentEventId,
                        eventId = paymentEvent.EventId,
                        eventType = paymentEvent.EventType,
                        createdAt = paymentEvent.CreatedAt,
                        payload = JsonSerializer.Deserialize<object>(paymentEvent.Payload)
                    };

                    await publisher.PublishAsync(
                        paymentEvent.EventId,
                        JsonSerializer.Serialize(envelope),
                        ct);

                    paymentEvent.PublishedAt = DateTime.UtcNow;
                }

                if (unpublished.Count > 0)
                    await context.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Broker outbox publisher failed");
            }

            await Task.Delay(PollInterval, ct);
        }
    }
}
