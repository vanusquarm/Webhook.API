namespace Webhooks.API.Model;

public record WebhookData(
    string Id,
    string Type,
    DateTime CreatedAt,
    object Data);
