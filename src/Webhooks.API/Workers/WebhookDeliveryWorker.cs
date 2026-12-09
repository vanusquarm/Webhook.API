using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;
using Webhooks.API.Services;

namespace Webhooks.API.Workers;

/// <summary>
/// Background worker that sends webhooks to subscriber endpoints.
/// 
/// Responsibilities:
/// 1. Fetch pending webhook deliveries
/// 2. Build signed webhook payload
/// 3. POST to subscriber endpoint with timeout
/// 4. Record attempt result
/// 5. Schedule retry with exponential backoff on failure
/// 6. Mark delivery complete on success
/// 
/// Multiple instances can run independently (stateless design).
/// </summary>
public class WebhookDeliveryWorker(
    IServiceProvider serviceProvider,
    IHttpClientFactory httpClientFactory,
    ILogger<WebhookDeliveryWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private const int BatchSize = 50;
    private const int MaxRetries = 10;
    private const int InitialBackoffMs = 1000;
    private const int MaxBackoffMs = 60000;
    private const double JitterFactor = 0.1;
    private const int TimeoutMs = 30000;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("WebhookDeliveryWorker started");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingDeliveriesAsync(ct);
                await Task.Delay(PollInterval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in webhook delivery worker");
                await Task.Delay(PollInterval, ct);
            }
        }

        logger.LogInformation("WebhookDeliveryWorker stopped");
    }

    /// <summary>
    /// Fetches and processes pending webhook deliveries.
    /// </summary>
    private async Task ProcessPendingDeliveriesAsync(CancellationToken ct)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<WebhooksContext>();

        // Find deliveries ready for delivery:
        // 1. Not yet successful
        // 2. No next retry scheduled, or next retry time has passed
        var pendingDeliveries = await context.WebhookDeliveries
            .Include(d => d.Subscription!)
                .ThenInclude(s => s.Endpoint)
            .Include(d => d.Subscription!)
                .ThenInclude(s => s.Application)
            .Include(d => d.PaymentEvent)
            .Where(d => !d.IsSuccessful &&
                       (d.NextRetryAt == null || d.NextRetryAt <= DateTime.UtcNow) &&
                       d.AttemptCount < MaxRetries)
            .OrderBy(d => d.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(ct);

        if (!pendingDeliveries.Any())
            return;

        logger.LogDebug("Processing {Count} pending webhook deliveries", pendingDeliveries.Count);

        var tasks = pendingDeliveries.Select(d => SendWebhookAsync(d, context, ct));
        await Task.WhenAll(tasks);
    }

    /// <summary>
    /// Sends a single webhook delivery.
    /// </summary>
    private async Task SendWebhookAsync(WebhookDelivery delivery, WebhooksContext context, CancellationToken ct)
    {
        var endpoint = delivery.Subscription?.Endpoint;
        var application = delivery.Subscription?.Application;
        var paymentEvent = delivery.PaymentEvent;

        if (endpoint == null || application == null || paymentEvent == null)
        {
            logger.LogError("Missing configuration for delivery {DeliveryId}", delivery.DeliveryId);
            return;
        }

        if (!endpoint.IsActive)
        {
            logger.LogWarning(
                "Skipping delivery {DeliveryId} to inactive endpoint {EndpointId}",
                delivery.DeliveryId, endpoint.EndpointId);
            return;
        }

        // Validate SSRF
        var allowPrivate = false;  // Set to true only for dev/test environments
        if (!await WebhookSecurity.IsAllowedTargetAsync(endpoint.CallbackUrl, allowPrivate, ct))
        {
            logger.LogError(
                "Webhook URL validation failed for delivery {DeliveryId} to {CallbackUrl}",
                delivery.DeliveryId, endpoint.CallbackUrl);
            return;
        }

        var startTime = DateTime.UtcNow;
        int? statusCode = null;
        string? errorMessage = null;
        string? responseBody = null;
        int durationMs = 0;

        try
        {
            var httpClient = httpClientFactory.CreateClient("webhooks");
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // Build webhook payload
            var payload = new
            {
                id = delivery.DeliveryId,
                eventId = paymentEvent.EventId,
                eventType = paymentEvent.EventType,
                timestamp = timestamp,
                attempt = delivery.AttemptCount + 1,
                data = ParsePayload(paymentEvent.Payload)
            };

            var jsonPayload = JsonSerializer.Serialize(payload);
            var signature = WebhookSecurity.Sign(application.SigningSecret, timestamp, jsonPayload);

            var request = new HttpRequestMessage
            {
                Method = HttpMethod.Post,
                RequestUri = new Uri(endpoint.CallbackUrl, UriKind.Absolute),
                Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json")
            };

            request.Headers.Add("X-Webhook-Signature", signature);
            request.Headers.Add("X-Webhook-Timestamp", timestamp.ToString());
            request.Headers.Add("X-Webhook-Id", delivery.DeliveryId);

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(TimeoutMs));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, ct);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var response = await httpClient.SendAsync(request, linkedCts.Token);
            sw.Stop();
            durationMs = (int)sw.ElapsedMilliseconds;

            statusCode = (int)response.StatusCode;
            responseBody = (await response.Content.ReadAsStringAsync(ct)).Truncate(2000);

            if (response.IsSuccessStatusCode)
            {
                logger.LogInformation(
                    "Webhook delivery {DeliveryId} to {EndpointId} successful " +
                    "(status {StatusCode}, {DurationMs}ms)",
                    delivery.DeliveryId, endpoint.EndpointId, statusCode, durationMs);

                await MarkDeliverySuccessfulAsync(delivery, statusCode.Value, responseBody, durationMs, context, ct);
            }
            else
            {
                errorMessage = $"HTTP {statusCode}";
                logger.LogWarning(
                    "Webhook delivery {DeliveryId} to {EndpointId} failed with status {StatusCode}",
                    delivery.DeliveryId, endpoint.EndpointId, statusCode);

                await ScheduleRetryAsync(delivery, statusCode.Value, responseBody, durationMs, errorMessage, context, ct);
            }
        }
        catch (OperationCanceledException)
        {
            durationMs = (int)(DateTime.UtcNow - startTime).TotalMilliseconds;
            errorMessage = "Request timeout";
            logger.LogWarning(
                "Webhook delivery {DeliveryId} to {EndpointId} timed out after {DurationMs}ms",
                delivery.DeliveryId, endpoint.CallbackUrl, durationMs);

            await ScheduleRetryAsync(delivery, 0, null, durationMs, errorMessage, context, ct);
        }
        catch (HttpRequestException ex)
        {
            durationMs = (int)(DateTime.UtcNow - startTime).TotalMilliseconds;
            errorMessage = ex.Message;
            logger.LogError(ex,
                "Webhook delivery {DeliveryId} to {EndpointId} failed: {ErrorMessage}",
                delivery.DeliveryId, endpoint.CallbackUrl, ex.Message);

            await ScheduleRetryAsync(delivery, 0, null, durationMs, errorMessage, context, ct);
        }
        catch (Exception ex)
        {
            durationMs = (int)(DateTime.UtcNow - startTime).TotalMilliseconds;
            errorMessage = ex.GetType().Name + ": " + ex.Message;
            logger.LogError(ex,
                "Unexpected error in webhook delivery {DeliveryId}: {ErrorMessage}",
                delivery.DeliveryId, errorMessage);

            await ScheduleRetryAsync(delivery, 0, null, durationMs, errorMessage, context, ct);
        }
    }

    /// <summary>
    /// Records successful delivery and updates delivery record.
    /// </summary>
    private async Task MarkDeliverySuccessfulAsync(
        WebhookDelivery delivery,
        int statusCode,
        string? responseBody,
        int durationMs,
        WebhooksContext context,
        CancellationToken ct)
    {
        var attempt = new DeliveryAttempt
        {
            AttemptId = GenerateId("att"),
            DeliveryId = delivery.DeliveryId,
            HttpStatusCode = statusCode,
            ResponseBody = responseBody,
            DurationMs = durationMs,
            CreatedAt = DateTime.UtcNow
        };

        delivery.IsSuccessful = true;
        delivery.AttemptCount++;
        delivery.LastAttemptAt = DateTime.UtcNow;
        delivery.HttpStatusCode = statusCode;

        await context.DeliveryAttempts.AddAsync(attempt, ct);
        context.Update(delivery);
        await context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Records failed delivery attempt and schedules retry with exponential backoff + jitter.
    /// </summary>
    private async Task ScheduleRetryAsync(
        WebhookDelivery delivery,
        int statusCode,
        string? responseBody,
        int durationMs,
        string? errorMessage,
        WebhooksContext context,
        CancellationToken ct)
    {
        var attempt = new DeliveryAttempt
        {
            AttemptId = GenerateId("att"),
            DeliveryId = delivery.DeliveryId,
            HttpStatusCode = statusCode,
            ResponseBody = responseBody,
            DurationMs = durationMs,
            ErrorMessage = errorMessage,
            CreatedAt = DateTime.UtcNow
        };

        delivery.AttemptCount++;
        delivery.LastAttemptAt = DateTime.UtcNow;
        if (statusCode > 0) delivery.HttpStatusCode = statusCode;

        if (delivery.AttemptCount >= MaxRetries)
        {
            logger.LogWarning(
                "Webhook delivery {DeliveryId} exceeded max retries ({MaxRetries})",
                delivery.DeliveryId, MaxRetries);
            // Don't schedule another retry; it will be picked up by dead-letter handling
        }
        else
        {
            // Calculate next retry time: exponential backoff with jitter
            var backoffMs = Math.Min(
                InitialBackoffMs * (1 << (delivery.AttemptCount - 1)),
                MaxBackoffMs);

            var jitter = (Random.Shared.NextDouble() - 0.5) * 2 * JitterFactor;
            var jitteredBackoffMs = (int)(backoffMs * (1 + jitter));
            jitteredBackoffMs = Math.Max(100, jitteredBackoffMs);  // Minimum 100ms

            delivery.NextRetryAt = DateTime.UtcNow.AddMilliseconds(jitteredBackoffMs);

            logger.LogInformation(
                "Scheduled retry for delivery {DeliveryId} at {NextRetryAt} (attempt {Attempt}/{MaxRetries})",
                delivery.DeliveryId, delivery.NextRetryAt, delivery.AttemptCount, MaxRetries);
        }

        await context.DeliveryAttempts.AddAsync(attempt, ct);
        context.Update(delivery);
        await context.SaveChangesAsync(ct);
    }

    // Payloads are stored as JSON text; embed them as JSON rather than as an escaped string.
    private static object? ParsePayload(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return payload;
        }
    }

    private static string GenerateId(string prefix) =>
        $"{prefix}_{Guid.NewGuid().ToString("N").Substring(0, 12)}";
}

/// <summary>
/// Dispatcher background worker for event dispatch (separate from delivery).
/// </summary>
public class EventDispatchWorker(
    IServiceProvider serviceProvider,
    ILogger<EventDispatchWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("EventDispatchWorker started");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceProvider.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<EventDispatchService>();
                await dispatcher.DispatchPendingEventsAsync(ct);
                await Task.Delay(PollInterval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error in event dispatch worker");
                await Task.Delay(PollInterval, ct);
            }
        }

        logger.LogInformation("EventDispatchWorker stopped");
    }
}
