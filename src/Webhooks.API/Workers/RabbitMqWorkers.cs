using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Webhooks.API.Services;

namespace Webhooks.API.Workers;

public class RabbitMqEventDispatchWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<RabbitMqEventDispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var section = configuration.GetSection("RabbitMQ");
        var exchange = section["Exchange"] ?? "webhook-events";
        var queue = section["Queue"] ?? "webhook-event-dispatch";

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

        using var connection = await factory.CreateConnectionAsync(ct);
        using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: false, publisherConfirmationTrackingEnabled: false),
            ct);

        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Topic, true, false, null, false, ct);
        await channel.QueueDeclareAsync(queue, true, false, false, null, false, ct);
        await channel.QueueBindAsync(queue, exchange, "#", null, false, ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, args) =>
        {
            try
            {
                using var document = JsonDocument.Parse(args.Body.ToArray());
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    logger.LogError("RabbitMQ message {DeliveryTag} is not a valid event envelope", args.DeliveryTag);
                    await channel.BasicNackAsync(args.DeliveryTag, false, false, ct);
                    return;
                }

                var root = document.RootElement;
                string? eventIdentifier = null;
                if (root.TryGetProperty("paymentEventId", out var idElement) &&
                    idElement.ValueKind == JsonValueKind.String)
                {
                    eventIdentifier = idElement.GetString();
                }

                if (string.IsNullOrWhiteSpace(eventIdentifier) &&
                    root.TryGetProperty("eventId", out idElement) &&
                    idElement.ValueKind == JsonValueKind.String)
                {
                    eventIdentifier = idElement.GetString();
                }

                if (string.IsNullOrWhiteSpace(eventIdentifier))
                {
                    logger.LogError("RabbitMQ message {DeliveryTag} is not a valid event envelope", args.DeliveryTag);
                    await channel.BasicNackAsync(args.DeliveryTag, false, false, ct);
                    return;
                }

                using var scope = scopeFactory.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<EventDispatchService>();
                await dispatcher.DispatchEventAsync(eventIdentifier, ct);
                await channel.BasicAckAsync(args.DeliveryTag, false, ct);

                logger.LogDebug("Acknowledged RabbitMQ event {EventIdentifier}", eventIdentifier);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "RabbitMQ event dispatch failed; message will be requeued");
                await channel.BasicNackAsync(args.DeliveryTag, false, true, ct);
            }
        };

        await channel.BasicConsumeAsync(queue, false, consumer, ct);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
