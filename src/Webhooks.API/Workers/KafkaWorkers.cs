using System.Text.Json;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Services;

namespace Webhooks.API.Workers;

public class KafkaOutboxPublisher(
    IServiceScopeFactory scopeFactory,
    IProducer<string, string> producer,
    IConfiguration configuration,
    ILogger<KafkaOutboxPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var topic = configuration["Kafka:EventTopic"] ?? "webhook-events";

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

                    var result = await producer.ProduceAsync(
                        topic,
                        new Message<string, string>
                        {
                            Key = paymentEvent.EventId,
                            Value = JsonSerializer.Serialize(envelope)
                        },
                        ct);

                    paymentEvent.PublishedAt = DateTime.UtcNow;
                    logger.LogDebug(
                        "Published webhook event {PaymentEventId} to Kafka partition {Partition} offset {Offset}",
                        paymentEvent.PaymentEventId,
                        result.Partition,
                        result.Offset);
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
                logger.LogError(ex, "Kafka outbox publisher failed");
            }

            await Task.Delay(PollInterval, ct);
        }
    }

    public override void Dispose()
    {
        producer.Flush(TimeSpan.FromSeconds(5));
        base.Dispose();
    }
}

public class KafkaEventDispatchWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<KafkaEventDispatchWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) =>
        ConsumeAsync(ct);

    private async Task ConsumeAsync(CancellationToken ct)
    {
        var consumerConfig = new ConsumerConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"] ?? "localhost:9092",
            SecurityProtocol = SecurityProtocol.SaslSsl,
            SaslMechanism = SaslMechanism.ScramSha256,
            SaslUsername = configuration["Kafka:SaslUsername"],
            SaslPassword = configuration["Kafka:SaslPassword"],
            SslCaLocation = configuration["Kafka:SslCaLocation"],
            GroupId = configuration["Kafka:ConsumerGroup"] ?? "webhook-event-dispatch",
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            AutoOffsetReset = AutoOffsetReset.Earliest
        };
        var topic = configuration["Kafka:EventTopic"] ?? "webhook-events";

        using var consumer = new ConsumerBuilder<string, string>(consumerConfig).Build();
        consumer.Subscribe(topic);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var result = consumer.Consume(ct);
                    using var document = JsonDocument.Parse(result.Message.Value);

                    if (!document.RootElement.TryGetProperty("paymentEventId", out var idElement))
                    {
                        logger.LogError("Kafka message at offset {Offset} has no paymentEventId", result.Offset);
                        consumer.Commit(result);
                        continue;
                    }

                    var paymentEventId = idElement.GetString();
                    if (string.IsNullOrWhiteSpace(paymentEventId))
                    {
                        consumer.Commit(result);
                        continue;
                    }

                    using var scope = scopeFactory.CreateScope();
                    var dispatcher = scope.ServiceProvider.GetRequiredService<EventDispatchService>();
                    await dispatcher.DispatchEventAsync(paymentEventId, ct);
                    consumer.Commit(result);

                    logger.LogDebug(
                        "Committed Kafka event {PaymentEventId} at partition {Partition} offset {Offset}",
                        paymentEventId,
                        result.Partition,
                        result.Offset);
                }
                catch (ConsumeException ex)
                {
                    logger.LogError(ex, "Kafka consume error: {Reason}", ex.Error.Reason);
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Kafka event dispatch failed; offset will not be committed");
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                }
            }
        }
        finally
        {
            consumer.Close();
        }
    }
}
