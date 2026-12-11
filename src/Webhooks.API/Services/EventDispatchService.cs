using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;

namespace Webhooks.API.Services;

/// <summary>
/// Dispatches payment events to webhook deliveries based on subscription patterns.
/// 
/// This service implements the Transactional Outbox pattern:
/// 1. Payment events are stored in WebhookEventOutbox table when received
/// 2. This dispatcher retrieves unprocessed events
/// 3. Matches events against subscription patterns
/// 4. Creates WebhookDelivery records for each matching subscription
/// 5. Marks PaymentEvent as processed
/// 
/// Independent WebhookDeliveryWorker handles actual HTTP delivery.
/// </summary>
public class EventDispatchService(
    WebhooksContext context,
    ILogger<EventDispatchService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Processes unprocessed payment events and creates deliveries for matching subscriptions.
    /// </summary>
    public async Task DispatchPendingEventsAsync(CancellationToken ct = default)
    {
        try
        {
            var pendingEvents = await context.WebhookEventOutbox
                .Where(e => !e.IsProcessed)
                .OrderBy(e => e.CreatedAt)
                .Take(500)
                .ToListAsync(ct);

            if (pendingEvents.Count == 0)
                return;

            var subscriptions = await context.WebhookSubscriptions
                .Include(s => s.Endpoint)
                .Include(s => s.Application)
                .Where(s => s.IsActive && s.Application!.IsEnabled)
                .AsNoTracking()
                .ToListAsync(ct);

            var now = DateTime.UtcNow;
            var deliveries = new List<WebhookDelivery>();

            foreach (var paymentEvent in pendingEvents)
            {
                var matches = subscriptions
                    .Where(s => WildcardEventMatcher.Matches(s.EventPattern, paymentEvent.EventType));

                foreach (var subscription in matches)
                {
                    deliveries.Add(new WebhookDelivery
                    {
                        DeliveryId = GenerateId("del"),
                        SubscriptionId = subscription.SubscriptionId,
                        PaymentEventId = paymentEvent.PaymentEventId,
                        ApplicationId = subscription.ApplicationId,
                        EndpointId = subscription.EndpointId,
                        IsSuccessful = false,
                        AttemptCount = 0,
                        CreatedAt = now
                    });
                }

                paymentEvent.IsProcessed = true;
                paymentEvent.ProcessedAt = now;
            }

            await context.WebhookDeliveries.AddRangeAsync(deliveries, ct);
            await context.SaveChangesAsync(ct);

            logger.LogDebug(
                "Dispatched {EventCount} pending events into {DeliveryCount} deliveries",
                pendingEvents.Count, deliveries.Count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error in event dispatch service");
        }
    }

    public async Task DispatchEventAsync(string paymentEventId, CancellationToken ct = default)
    {
        var paymentEvent = await context.WebhookEventOutbox
            .FirstOrDefaultAsync(
                e => e.PaymentEventId == paymentEventId || e.EventId == paymentEventId,
                ct);

        if (paymentEvent == null)
        {
            logger.LogWarning("Broker event {EventIdentifier} was not found in the outbox", paymentEventId);
            return;
        }

        if (paymentEvent.IsProcessed)
            return;

        var subscriptions = await context.WebhookSubscriptions
            .Include(s => s.Endpoint)
            .Include(s => s.Application)
            .Where(s => s.IsActive && s.Application!.IsEnabled)
            .AsNoTracking()
            .ToListAsync(ct);

        var matches = subscriptions
            .Where(s => WildcardEventMatcher.Matches(s.EventPattern, paymentEvent.EventType))
            .ToList();

        var deliveries = matches.Select(subscription => new WebhookDelivery
        {
            DeliveryId = GenerateId("del"),
            SubscriptionId = subscription.SubscriptionId,
            PaymentEventId = paymentEvent.PaymentEventId,
            ApplicationId = subscription.ApplicationId,
            EndpointId = subscription.EndpointId,
            IsSuccessful = false,
            AttemptCount = 0,
            CreatedAt = DateTime.UtcNow
        }).ToList();

        await context.WebhookDeliveries.AddRangeAsync(deliveries, ct);
        paymentEvent.IsProcessed = true;
        paymentEvent.ProcessedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);

        logger.LogDebug(
            "Broker event {EventIdentifier} dispatched into {DeliveryCount} deliveries",
            paymentEventId, deliveries.Count);
    }

    private static string GenerateId(string prefix) =>
        $"{prefix}_{Guid.NewGuid().ToString("N").Substring(0, 12)}";
}
