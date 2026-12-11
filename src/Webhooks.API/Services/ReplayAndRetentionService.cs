using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;

namespace Webhooks.API.Services;

public class ReplayService(WebhooksContext context, ILogger<ReplayService> logger)
{
    public async Task<WebhookReplayJob> CreateJobAsync(
        ReplayRequest request,
        CancellationToken ct = default)
    {
        if (request.FromCreatedAt.HasValue && request.ToCreatedAt.HasValue &&
            request.FromCreatedAt.Value > request.ToCreatedAt.Value)
        {
            throw new ArgumentException("FromCreatedAt must be before or equal to ToCreatedAt.");
        }

        var maxEvents = Math.Clamp(request.MaxEvents, 1, 100000);
        var job = new WebhookReplayJob
        {
            ReplayJobId = $"rpl_{Guid.NewGuid():N}"[..20],
            Status = "Pending",
            FromCreatedAt = request.FromCreatedAt,
            ToCreatedAt = request.ToCreatedAt,
            EventType = request.EventType,
            ApplicationId = request.ApplicationId,
            SubscriptionId = request.SubscriptionId,
            MaxEvents = maxEvents
        };

        await context.WebhookReplayJobs.AddAsync(job, ct);
        await context.SaveChangesAsync(ct);
        return job;
    }

    public async Task ExecutePendingJobsAsync(CancellationToken ct = default)
    {
        var jobs = await context.WebhookReplayJobs
            .Where(j => j.Status == "Pending")
            .OrderBy(j => j.CreatedAt)
            .Take(5)
            .ToListAsync(ct);

        foreach (var job in jobs)
        {
            try
            {
                await ExecuteJobAsync(job, ct);
            }
            catch (Exception ex)
            {
                job.Status = "Failed";
                job.ErrorMessage = ex.Message;
                job.CompletedAt = DateTime.UtcNow;
                await context.SaveChangesAsync(ct);
                logger.LogError(ex, "Replay job {ReplayJobId} failed", job.ReplayJobId);
            }
        }
    }

    private async Task ExecuteJobAsync(WebhookReplayJob job, CancellationToken ct)
    {
        job.Status = "Running";
        job.StartedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);

        var eventQuery = context.WebhookEventOutbox.AsQueryable()
            .Where(e => e.CreatedAt >= (job.FromCreatedAt ?? DateTime.MinValue));

        if (job.ToCreatedAt.HasValue)
            eventQuery = eventQuery.Where(e => e.CreatedAt <= job.ToCreatedAt.Value);
        if (!string.IsNullOrWhiteSpace(job.EventType))
            eventQuery = eventQuery.Where(e => e.EventType == job.EventType);

        var events = await eventQuery
            .OrderBy(e => e.CreatedAt)
            .Take(job.MaxEvents)
            .ToListAsync(ct);

        job.MatchedEventCount = events.Count;

        foreach (var paymentEvent in events)
        {
            var subscriptions = context.WebhookSubscriptions
                .Include(s => s.Endpoint)
                .Include(s => s.Application)
                .Where(s => s.IsActive && s.Application!.IsEnabled);

            if (!string.IsNullOrWhiteSpace(job.ApplicationId))
                subscriptions = subscriptions.Where(s => s.ApplicationId == job.ApplicationId);
            if (!string.IsNullOrWhiteSpace(job.SubscriptionId))
                subscriptions = subscriptions.Where(s => s.SubscriptionId == job.SubscriptionId);

            var matches = await subscriptions.ToListAsync(ct);
            var deliveries = matches
                .Where(s => WildcardEventMatcher.Matches(s.EventPattern, paymentEvent.EventType))
                .Select(s => new WebhookDelivery
                {
                    DeliveryId = $"del_{Guid.NewGuid():N}"[..20],
                    SubscriptionId = s.SubscriptionId,
                    PaymentEventId = paymentEvent.PaymentEventId,
                    ApplicationId = s.ApplicationId,
                    EndpointId = s.EndpointId,
                    IsSuccessful = false,
                    AttemptCount = 0,
                    CreatedAt = DateTime.UtcNow,
                    ReplayJobId = job.ReplayJobId,
                    NextRetryAt = DateTime.UtcNow
                })
                .ToList();

            await context.WebhookDeliveries.AddRangeAsync(deliveries, ct);
            job.CreatedDeliveryCount += deliveries.Count;
        }

        job.Status = "Completed";
        job.CompletedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        logger.LogInformation(
            "Completed replay job {ReplayJobId}: matched {EventCount} events and created {DeliveryCount} deliveries",
            job.ReplayJobId, job.MatchedEventCount, job.CreatedDeliveryCount);
    }
}

public class ReplayRequest
{
    public DateTime? FromCreatedAt { get; init; }
    public DateTime? ToCreatedAt { get; init; }
    public string? EventType { get; init; }
    public string? ApplicationId { get; init; }
    public string? SubscriptionId { get; init; }
    public int MaxEvents { get; init; } = 10000;
}

public class RetentionService(
    WebhooksContext context,
    IConfiguration configuration,
    ILogger<RetentionService> logger)
{
    public async Task ApplyRetentionAsync(CancellationToken ct = default)
    {
        var attemptsRetentionDays = Math.Max(1, configuration.GetValue("Retention:AttemptRetentionDays", 30));
        var deliveryRetentionDays = Math.Max(1, configuration.GetValue("Retention:DeliveryRetentionDays", 90));
        var eventRetentionDays = Math.Max(1, configuration.GetValue("Retention:EventRetentionDays", 365));

        var attemptCutoff = DateTime.UtcNow.AddDays(-attemptsRetentionDays);
        var deliveryCutoff = DateTime.UtcNow.AddDays(-deliveryRetentionDays);
        var eventCutoff = DateTime.UtcNow.AddDays(-eventRetentionDays);

        var expiredAttempts = await context.DeliveryAttempts
            .Where(a => a.CreatedAt < attemptCutoff)
            .ExecuteDeleteAsync(ct);

        var expiredDeliveries = await context.WebhookDeliveries
            .Where(d => d.CreatedAt < deliveryCutoff)
            .ExecuteDeleteAsync(ct);

        var expiredEvents = await context.WebhookEventOutbox
            .Where(e => e.CreatedAt < eventCutoff && e.IsProcessed && !e.Deliveries.Any())
            .ExecuteDeleteAsync(ct);

        logger.LogInformation(
            "Retention applied: deleted {AttemptCount} attempts, {DeliveryCount} deliveries, and {EventCount} events",
            expiredAttempts, expiredDeliveries, expiredEvents);
    }
}
