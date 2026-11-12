using Webhooks.API.Model;

namespace Webhooks.API.Services;

public class EventIngestor(IWebhooksRetriever retriever, ILogger<EventIngestor> logger)
{
    public async Task IngestAsync(string type, object message)
    {
        if (!Enum.TryParse<WebhookType>(type, ignoreCase: true, out var webhookType))
        {
            logger.LogWarning("Unknown webhook type: {Type}", type);
            return;
        }

        var subscriptions = await retriever.GetSubscriptionsOfType(webhookType);
        if (!subscriptions.Any())
        {
            logger.LogInformation("No subscriptions found for type: {Type}", type);
            return;
        }

        logger.LogInformation("Found {Count} subscriptions for type {Type}", subscriptions.Count(), type);
    }
}

