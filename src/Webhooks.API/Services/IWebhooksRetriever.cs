using Webhooks.API.Model;

namespace Webhooks.API.Services;

public interface IWebhooksRetriever
{
    Task<IEnumerable<LegacyWebhookSubscription>> GetSubscriptionsOfType(WebhookType type);
}
