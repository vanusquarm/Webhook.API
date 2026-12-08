using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;

namespace Webhooks.API.Services;

/// <summary>
/// Dispatches payment events to webhook deliveries based on subscription patterns.
/// 
/// This service implements the Transactional Outbox pattern:
/// 1. Payment events are stored in PaymentEvents table when received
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
            // Get unprocessed events (Outbox pattern)
            var pendingEvents = await context.IngestedPaymentEvents
                .Where(e => !e.IsProcessed)
                .OrderBy(e => e.CreatedAt)
                .Take(100)  // Batch size
                .ToListAsync(ct);

            if (!pendingEvents.Any())
                return;

            logger.LogDebug("Processing {Count} pending payment events", pendingEvents.Count);

            foreach (var paymentEvent in pendingEvents)
            {
                try
                {
                    await DispatchEventAsync(paymentEvent, ct);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to dispatch payment event {EventId}", paymentEvent.EventId);
                    // Continue processing other events
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error in event dispatch service");
        }
    }

    /// <summary>
    /// Dispatches a single payment event to all matching subscriptions.
    /// </summary>
    private async Task DispatchEventAsync(IngestedPaymentEvent paymentEvent, CancellationToken ct)
    {
        // Find all active subscriptions
        var subscriptions = await context.WebhookSubscriptions
            .Include(s => s.Endpoint)
            .Include(s => s.Application)
            .Where(s => s.IsActive && s.Application!.IsEnabled)
            .ToListAsync(ct);

        // Filter subscriptions matching the event pattern
        var matchingSubscriptions = subscriptions
            .Where(s => WildcardEventMatcher.Matches(s.EventPattern, paymentEvent.EventType))
            .ToList();

        if (!matchingSubscriptions.Any())
        {
            logger.LogInformation(
                "No matching subscriptions for event {EventId} of type {EventType}",
                paymentEvent.EventId, paymentEvent.EventType);

            // Mark as processed even with no subscribers
            paymentEvent.IsProcessed = true;
            paymentEvent.ProcessedAt = DateTime.UtcNow;
            context.Update(paymentEvent);
            await context.SaveChangesAsync(ct);
            return;
        }

        logger.LogInformation(
            "Found {Count} matching subscriptions for event {EventId} of type {EventType}",
            matchingSubscriptions.Count, paymentEvent.EventId, paymentEvent.EventType);

        // Create independent delivery record for each subscription
        var deliveries = new List<WebhookDelivery>();
        foreach (var subscription in matchingSubscriptions)
        {
            var delivery = new WebhookDelivery
            {
                DeliveryId = GenerateId("del"),
                SubscriptionId = subscription.SubscriptionId,
                PaymentEventId = paymentEvent.PaymentEventId,
                ApplicationId = subscription.ApplicationId,
                EndpointId = subscription.EndpointId,
                IsSuccessful = false,
                AttemptCount = 0,
                CreatedAt = DateTime.UtcNow
            };

            deliveries.Add(delivery);
            logger.LogDebug(
                "Created delivery {DeliveryId} for subscription {SubscriptionId} to endpoint {EndpointId}",
                delivery.DeliveryId, subscription.SubscriptionId, subscription.EndpointId);
        }

        // Persist all deliveries and mark event as processed
        await context.WebhookDeliveries.AddRangeAsync(deliveries, ct);
        
        paymentEvent.IsProcessed = true;
        paymentEvent.ProcessedAt = DateTime.UtcNow;
        context.Update(paymentEvent);

        await context.SaveChangesAsync(ct);

        logger.LogInformation(
            "Dispatched event {EventId} to {Count} subscriptions",
            paymentEvent.EventId, deliveries.Count);
    }

    private static string GenerateId(string prefix) =>
        $"{prefix}_{Guid.NewGuid().ToString("N").Substring(0, 12)}";
}
