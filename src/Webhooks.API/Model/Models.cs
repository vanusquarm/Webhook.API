using Webhooks.API.Events;

namespace Webhooks.API.Model;

public enum WebhookType
{
    PaymentSucceeded = 0,
    PaymentFailed = 1,
    PaymentRefunded = 2,
    PaymentDisputed = 3
}

/// <summary>
/// Legacy webhook subscription model (kept for backward compatibility)
/// </summary>
public class LegacyWebhookSubscription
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


public class PaymentStatusTracking
{
    public int Id { get; set; }
    public string PaymentId { get; set; } = string.Empty;
    public string MerchantId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public PaymentProvider Provider { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? FailureReason { get; set; }
    public string? ErrorCode { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string? Metadata { get; set; }
    
    public int RetryCount { get; set; }
    public DateTime? NextRetryAt { get; set; }
}
