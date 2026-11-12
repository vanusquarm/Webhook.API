using Webhooks.API.Infrastructure;
using Webhooks.API.Model;

namespace Webhooks.API.Services;

public class DeliveryDispatcher(
    IServiceScopeFactory scopeFactory,
    IWebhooksSender webhooksSender,
    IWebhooksRetriever retriever,
    ILogger<DeliveryDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await DispatchBatchAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Dispatch loop error");
            }
        }
    }

    private async Task DispatchBatchAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();

        var allTypes = Enum.GetValues(typeof(WebhookType)).Cast<WebhookType>();

        foreach (var webhookType in allTypes)
        {
            try
            {
                var subscriptions = await retriever.GetSubscriptionsOfType(webhookType);
                if (!subscriptions.Any())
                {
                    continue;
                }

                var data = new WebhookData(
                    Id: Guid.NewGuid().ToString(),
                    Type: webhookType.ToString(),
                    CreatedAt: DateTime.UtcNow,
                    Data: new { message = $"Webhook of type {webhookType}" });

                await webhooksSender.SendAll(subscriptions, data);

                logger.LogInformation("Dispatched {Count} webhooks of type {Type}", subscriptions.Count(), webhookType);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error dispatching webhooks for type {Type}", webhookType);
            }
        }
    }
}

