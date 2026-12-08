using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;

namespace Webhooks.API.Services;

/// <summary>
/// Handles ingestion of payment events from providers.
/// 
/// Uses the Transactional Outbox pattern:
/// - Receives event from provider
/// - Stores event in PaymentEvents table
/// - Returns success to provider immediately
/// - Background EventDispatchWorker processes events asynchronously
/// 
/// This prevents event loss even if delivery workers crash.
/// </summary>
public class PaymentEventIngestorService(
    WebhooksContext context,
    ILogger<PaymentEventIngestorService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Ingests a payment event from a provider.
    /// 
    /// Returns immediately after persisting; dispatch happens asynchronously.
    /// </summary>
    public async Task<string> IngestEventAsync(
        string eventType,
        string eventId,
        string payload,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(eventType) || string.IsNullOrEmpty(eventId) || string.IsNullOrEmpty(payload))
        {
            throw new ArgumentException("EventType, EventId, and Payload are required");
        }

        // Check for duplicate (idempotency)
        var existing = await context.IngestedPaymentEvents
            .FirstOrDefaultAsync(e => e.EventId == eventId, ct);

        if (existing != null)
        {
            logger.LogWarning("Duplicate event {EventId} received; ignoring", eventId);
            return existing.PaymentEventId;
        }

        // Store event (Transactional Outbox)
        var paymentEvent = new IngestedPaymentEvent
        {
            PaymentEventId = GenerateId("evt"),
            EventId = eventId,
            EventType = eventType,
            Payload = payload,
            IsProcessed = false,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            await context.IngestedPaymentEvents.AddAsync(paymentEvent, ct);
            await context.SaveChangesAsync(ct);

            logger.LogInformation(
                "Ingested payment event {EventId} of type {EventType}; " +
                "will be dispatched asynchronously",
                eventId, eventType);

            return paymentEvent.PaymentEventId;
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UNIQUE constraint failed") == true)
        {
            logger.LogWarning("Duplicate event {EventId} detected during insert", eventId);
            var existing2 = await context.IngestedPaymentEvents
                .FirstOrDefaultAsync(e => e.EventId == eventId, ct);
            return existing2?.PaymentEventId ?? throw new InvalidOperationException($"Failed to ingest event {eventId}", ex);
        }
    }

    private static string GenerateId(string prefix) =>
        $"{prefix}_{Guid.NewGuid().ToString("N").Substring(0, 12)}";
}
