using Webhooks.API.Model;

namespace Webhooks.API.Services;

public interface IWebhooksSender
{
    Task SendAll(IEnumerable<LegacyWebhookSubscription> receivers, WebhookData data);
}
