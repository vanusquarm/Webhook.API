namespace Webhooks.API.Events;

public enum PaymentProvider
{
    MobileMoney,
    Ghipps,
    Crypt,
    Unknown
}

public enum PaymentStatus
{
    Pending,
    Processing,
    Completed,
    Failed,
    Refunded,
    Disputed
}

public abstract record PaymentEvent(
    string PaymentId,
    string MerchantId,
    string CorrelationId,
    DateTime OccurredAt,
    PaymentProvider Provider);

[EventRoutingKey("payment.succeeded")]
public record PaymentSucceededEvent(
    string PaymentId,
    string MerchantId,
    string CorrelationId,
    DateTime OccurredAt,
    PaymentProvider Provider,
    decimal Amount,
    string Currency,
    Dictionary<string, object>? Metadata) : PaymentEvent(PaymentId, MerchantId, CorrelationId, OccurredAt, Provider);

[EventRoutingKey("payment.failed")]
public record PaymentFailedEvent(
    string PaymentId,
    string MerchantId,
    string CorrelationId,
    DateTime OccurredAt,
    PaymentProvider Provider,
    string FailureReason,
    string? ErrorCode) : PaymentEvent(PaymentId, MerchantId, CorrelationId, OccurredAt, Provider);

[EventRoutingKey("payment.refunded")]
public record PaymentRefundedEvent(
    string PaymentId,
    string MerchantId,
    string CorrelationId,
    DateTime OccurredAt,
    PaymentProvider Provider,
    decimal RefundAmount,
    string Currency) : PaymentEvent(PaymentId, MerchantId, CorrelationId, OccurredAt, Provider);

