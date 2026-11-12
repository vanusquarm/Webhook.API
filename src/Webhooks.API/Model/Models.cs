namespace Webhooks.API.Model;

public enum WebhookType
{
    PaymentSucceeded = 0,
    PaymentFailed = 1,
    PaymentRefunded = 2,
    PaymentDisputeCreated = 3
}

public class WebhookSubscription
{
    public int Id { get; set; }
    public WebhookType Type { get; set; }
    public DateTime Date { get; set; }
    public string? DestUrl { get; set; }
    public string? Token { get; set; }
    public string? UserId { get; set; }
}

public record WebhookSubscriptionRequest(
    string Url,
    string GrantUrl,
    string? Token,
    string Event);
