namespace Webhooks.API.Model;

/// <summary>
/// Represents a consumer application that can subscribe to webhook events.
/// </summary>
public class Application
{
    public string ApplicationId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SigningSecret { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? Description { get; set; }

    public ICollection<WebhookEndpoint> Endpoints { get; set; } = new List<WebhookEndpoint>();
    public ICollection<WebhookSubscription> Subscriptions { get; set; } = new List<WebhookSubscription>();
    public ICollection<ApplicationEventPermission> EventPermissions { get; set; } = new List<ApplicationEventPermission>();
}

/// <summary>
/// Represents a webhook callback URL registered for an application.
/// </summary>
public class WebhookEndpoint
{
    public string EndpointId { get; set; } = string.Empty;
    public string ApplicationId { get; set; } = string.Empty;
    public string CallbackUrl { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Application? Application { get; set; }
    public ICollection<WebhookSubscription> Subscriptions { get; set; } = new List<WebhookSubscription>();
}

/// <summary>
/// Represents a supported event type that can be published by payment providers.
/// </summary>
public class SupportedEventType
{
    public string EventTypeId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;  // e.g., "status.completed.mobilemoney"
    public string Provider { get; set; } = string.Empty;    // e.g., "mobilemoney"
    public string Outcome { get; set; } = string.Empty;     // e.g., "completed"
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ApplicationEventPermission> Permissions { get; set; } = new List<ApplicationEventPermission>();
}

/// <summary>
/// Controls which event types an application is allowed to subscribe to.
/// </summary>
public class ApplicationEventPermission
{
    public string PermissionId { get; set; } = string.Empty;
    public string ApplicationId { get; set; } = string.Empty;
    public string EventTypeId { get; set; } = string.Empty;
    public bool IsSubscribableBy { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Application? Application { get; set; }
    public SupportedEventType? EventType { get; set; }
}

/// <summary>
/// Represents an application's subscription to one or more event types with wildcard support.
/// </summary>
public class WebhookSubscription
{
    public string SubscriptionId { get; set; } = string.Empty;
    public string ApplicationId { get; set; } = string.Empty;
    public string EndpointId { get; set; } = string.Empty;
    public string EventPattern { get; set; } = string.Empty;  // e.g., "status.completed.*"
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DeactivatedAt { get; set; }

    public Application? Application { get; set; }
    public WebhookEndpoint? Endpoint { get; set; }
    public ICollection<WebhookDelivery> Deliveries { get; set; } = new List<WebhookDelivery>();
}

/// <summary>
/// Represents an event received from a payment provider (Transactional Outbox).
/// Note: This is distinct from Events.PaymentEvent which is the event contract.
/// </summary>
public class WebhookEventOutbox
{
    public string PaymentEventId { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;        // Unique idempotency key
    public string EventType { get; set; } = string.Empty;      // e.g., "status.completed.mobilemoney"
    public string Payload { get; set; } = string.Empty;        // JSON payload
    public bool IsProcessed { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }
    public DateTime? PublishedAt { get; set; }

    public ICollection<WebhookDelivery> Deliveries { get; set; } = new List<WebhookDelivery>();
}

/// <summary>
/// Represents a webhook delivery attempt for a subscription.
/// One per subscription per event (independent delivery records).
/// </summary>
public class WebhookDelivery
{
    public string DeliveryId { get; set; } = string.Empty;
    public string SubscriptionId { get; set; } = string.Empty;
    public string PaymentEventId { get; set; } = string.Empty;
    public string ApplicationId { get; set; } = string.Empty;
    public string EndpointId { get; set; } = string.Empty;
    
    public int? HttpStatusCode { get; set; }
    public bool IsSuccessful { get; set; } = false;
    public int AttemptCount { get; set; } = 0;
    
    public DateTime? NextRetryAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? ReplayJobId { get; set; }

    public WebhookSubscription? Subscription { get; set; }
    public WebhookEventOutbox? PaymentEvent { get; set; }
    public ICollection<DeliveryAttempt> Attempts { get; set; } = new List<DeliveryAttempt>();
}

/// <summary>
/// Audit trail for each webhook delivery attempt.
/// </summary>
public class DeliveryAttempt
{
    public string AttemptId { get; set; } = string.Empty;
    public string DeliveryId { get; set; } = string.Empty;
    
    public int HttpStatusCode { get; set; }
    public string? ResponseBody { get; set; }  // Truncated to 2KB
    public int DurationMs { get; set; }
    public string? ErrorMessage { get; set; }
    
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public WebhookDelivery? Delivery { get; set; }
}

public class WebhookReplayJob
{
    public string ReplayJobId { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public DateTime? FromCreatedAt { get; set; }
    public DateTime? ToCreatedAt { get; set; }
    public string? EventType { get; set; }
    public string? ApplicationId { get; set; }
    public string? SubscriptionId { get; set; }
    public int MaxEvents { get; set; } = 10000;
    public int MatchedEventCount { get; set; }
    public int CreatedDeliveryCount { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
