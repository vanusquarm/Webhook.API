using Microsoft.EntityFrameworkCore;
using Webhooks.API.Events;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;

namespace Webhooks.API.Services;

public interface IPaymentStatusService
{
    Task RecordPaymentAsync(PaymentEvent @event, CancellationToken ct);
    Task<PaymentStatusTracking?> GetPaymentStatusAsync(string paymentId, CancellationToken ct);
    Task<IEnumerable<PaymentStatusTracking>> GetMerchantPaymentsAsync(string merchantId, PaymentStatus? status = null, CancellationToken ct = default);
    Task<IEnumerable<PaymentStatusTracking>> GetProviderPaymentsAsync(PaymentProvider provider, PaymentStatus status, CancellationToken ct);
    Task RetryFailedPaymentsAsync(CancellationToken ct);
}

public class PaymentStatusService(
    WebhooksContext db,
    ILogger<PaymentStatusService> logger) : IPaymentStatusService
{
    private static readonly TimeSpan[] RetryBackoff = new[]
    {
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(6)
    };

    public async Task RecordPaymentAsync(PaymentEvent @event, CancellationToken ct)
    {
        var existingPayment = await db.PaymentStatuses
            .FirstOrDefaultAsync(p => p.PaymentId == @event.PaymentId && p.MerchantId == @event.MerchantId, ct);

        if (existingPayment != null)
        {
            UpdatePaymentStatus(existingPayment, @event);
            db.PaymentStatuses.Update(existingPayment);
        }
        else
        {
            var tracking = CreatePaymentTracking(@event);
            db.PaymentStatuses.Add(tracking);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Recorded payment {PaymentId} for merchant {MerchantId} with status {Status}",
            @event.PaymentId, @event.MerchantId, GetStatusFromEvent(@event));
    }

    public async Task<PaymentStatusTracking?> GetPaymentStatusAsync(string paymentId, CancellationToken ct)
    {
        return await db.PaymentStatuses
            .FirstOrDefaultAsync(p => p.PaymentId == paymentId, ct);
    }

    public async Task<IEnumerable<PaymentStatusTracking>> GetMerchantPaymentsAsync(
        string merchantId, PaymentStatus? status = null, CancellationToken ct = default)
    {
        var query = db.PaymentStatuses.Where(p => p.MerchantId == merchantId);
        if (status.HasValue)
        {
            query = query.Where(p => p.Status == status.Value);
        }
        return await query.OrderByDescending(p => p.UpdatedAt).ToListAsync(ct);
    }

    public async Task<IEnumerable<PaymentStatusTracking>> GetProviderPaymentsAsync(
        PaymentProvider provider, PaymentStatus status, CancellationToken ct)
    {
        return await db.PaymentStatuses
            .Where(p => p.Provider == provider && p.Status == status)
            .OrderBy(p => p.UpdatedAt)
            .ToListAsync(ct);
    }

    public async Task RetryFailedPaymentsAsync(CancellationToken ct)
    {
        var failedPayments = await db.PaymentStatuses
            .Where(p => p.Status == PaymentStatus.Failed && p.NextRetryAt <= DateTime.UtcNow)
            .ToListAsync(ct);

        foreach (var payment in failedPayments)
        {
            if (payment.RetryCount < RetryBackoff.Length)
            {
                payment.RetryCount++;
                payment.NextRetryAt = DateTime.UtcNow + RetryBackoff[payment.RetryCount - 1];
                logger.LogInformation(
                    "Scheduled retry for payment {PaymentId}, attempt {Attempt}",
                    payment.PaymentId, payment.RetryCount);
            }
            else
            {
                logger.LogError("Payment {PaymentId} exceeded max retries", payment.PaymentId);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static PaymentStatusTracking CreatePaymentTracking(PaymentEvent @event)
    {
        return new PaymentStatusTracking
        {
            PaymentId = @event.PaymentId,
            MerchantId = @event.MerchantId,
            CorrelationId = @event.CorrelationId,
            Provider = @event.Provider,
            Status = GetStatusFromEvent(@event),
            CreatedAt = @event.OccurredAt,
            UpdatedAt = DateTime.UtcNow,
            CompletedAt = @event is PaymentSucceededEvent ? DateTime.UtcNow : null,
            Amount = @event is PaymentSucceededEvent pse ? pse.Amount : 0,
            Currency = @event is PaymentSucceededEvent pse2 ? pse2.Currency : "USD",
            FailureReason = @event is PaymentFailedEvent pfe ? pfe.FailureReason : null,
            ErrorCode = @event is PaymentFailedEvent pfe2 ? pfe2.ErrorCode : null
        };
    }

    private static void UpdatePaymentStatus(PaymentStatusTracking tracking, PaymentEvent @event)
    {
        tracking.Status = GetStatusFromEvent(@event);
        tracking.UpdatedAt = DateTime.UtcNow;

        if (@event is PaymentSucceededEvent pse)
        {
            tracking.Amount = pse.Amount;
            tracking.Currency = pse.Currency;
            tracking.CompletedAt = DateTime.UtcNow;
            tracking.RetryCount = 0;
        }
        else if (@event is PaymentFailedEvent pfe)
        {
            tracking.FailureReason = pfe.FailureReason;
            tracking.ErrorCode = pfe.ErrorCode;
            tracking.NextRetryAt = DateTime.UtcNow + TimeSpan.FromMinutes(1);
        }
        else if (@event is PaymentRefundedEvent pre)
        {
            tracking.Status = PaymentStatus.Refunded;
            tracking.Amount = pre.RefundAmount * -1;
        }
        else if (@event is PaymentDisputeCreatedEvent pde)
        {
            tracking.Status = PaymentStatus.Disputed;
        }
    }

    private static PaymentStatus GetStatusFromEvent(PaymentEvent @event)
    {
        return @event switch
        {
            PaymentSucceededEvent => PaymentStatus.Completed,
            PaymentFailedEvent => PaymentStatus.Failed,
            PaymentRefundedEvent => PaymentStatus.Refunded,
            PaymentDisputeCreatedEvent => PaymentStatus.Disputed,
            _ => PaymentStatus.Pending
        };
    }
}
