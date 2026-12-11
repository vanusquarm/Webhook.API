using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;
using Webhooks.API.Services;

namespace Webhooks.API;

/// <summary>
/// REST API endpoints for webhook subscription management.
/// </summary>
public static class WebhookSubscriptionApi
{
    public static RouteGroupBuilder MapWebhookSubscriptionApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/webhooks");

        // Application Management
        api.MapPost("/applications", CreateApplicationAsync);
        api.MapGet("/applications/{applicationId}", GetApplicationAsync);
        api.MapPatch("/applications/{applicationId}", UpdateApplicationAsync);
        api.MapDelete("/applications/{applicationId}", DeleteApplicationAsync);

        // Webhook Endpoint Management
        api.MapPost("/applications/{applicationId}/endpoints", RegisterEndpointAsync);
        api.MapGet("/applications/{applicationId}/endpoints", ListEndpointsAsync);
        api.MapPatch("/applications/{applicationId}/endpoints/{endpointId}", UpdateEndpointAsync);
        api.MapDelete("/applications/{applicationId}/endpoints/{endpointId}", DeleteEndpointAsync);

        // Subscription Management
        api.MapPost("/applications/{applicationId}/subscriptions", SubscribeAsync);
        api.MapGet("/applications/{applicationId}/subscriptions", ListSubscriptionsAsync);
        api.MapGet("/applications/{applicationId}/subscriptions/{subscriptionId}", GetSubscriptionAsync);
        api.MapPatch("/applications/{applicationId}/subscriptions/{subscriptionId}", UpdateSubscriptionAsync);
        api.MapDelete("/applications/{applicationId}/subscriptions/{subscriptionId}", UnsubscribeAsync);

        // Delivery History
        api.MapGet("/applications/{applicationId}/deliveries", ListDeliveriesAsync);
        api.MapGet("/applications/{applicationId}/deliveries/{deliveryId}", GetDeliveryAsync);
        api.MapPost("/applications/{applicationId}/deliveries/{deliveryId}/retry", RetryDeliveryAsync);

        // Event Ingestion
        api.MapPost("/events/ingest", IngestEventAsync)
            .RequireAuthorization("Bearer");

        // Supported Event Types (reference)
        api.MapGet("/event-types", ListSupportedEventTypesAsync);

        // Event replay
        api.MapPost("/replay", CreateReplayJobAsync);
        api.MapGet("/replay/{replayJobId}", GetReplayJobAsync);

        return api;
    }

    private static async Task<IResult> CreateApplicationAsync(
        CreateApplicationRequest request,
        WebhooksContext context,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ApplicationId) || string.IsNullOrWhiteSpace(request.Name))
            return Results.BadRequest("ApplicationId and Name are required");

        var existing = await context.Applications
            .FirstOrDefaultAsync(a => a.ApplicationId == request.ApplicationId, ct);
        if (existing != null)
            return Results.BadRequest("Application already exists");

        var app = new Application
        {
            ApplicationId = request.ApplicationId,
            Name = request.Name,
            Description = request.Description,
            SigningSecret = WebhookSecurity.GenerateSecret(),
            IsEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

        await context.Applications.AddAsync(app, ct);
        await context.SaveChangesAsync(ct);

        logger.LogInformation("Created application {ApplicationId}", app.ApplicationId);
        return Results.Created($"/api/webhooks/applications/{app.ApplicationId}", app);
    }

    private static async Task<IResult> GetApplicationAsync(
        string applicationId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var app = await context.Applications
            .FirstOrDefaultAsync(a => a.ApplicationId == applicationId, ct);
        return app != null ? Results.Ok(app) : Results.NotFound();
    }

    private static async Task<IResult> UpdateApplicationAsync(
        string applicationId,
        UpdateApplicationRequest request,
        WebhooksContext context,
        CancellationToken ct)
    {
        var app = await context.Applications
            .FirstOrDefaultAsync(a => a.ApplicationId == applicationId, ct);
        if (app == null) return Results.NotFound();

        if (!string.IsNullOrWhiteSpace(request.Name))
            app.Name = request.Name;
        if (!string.IsNullOrWhiteSpace(request.Description))
            app.Description = request.Description;
        if (request.IsEnabled.HasValue)
            app.IsEnabled = request.IsEnabled.Value;

        app.UpdatedAt = DateTime.UtcNow;
        context.Update(app);
        await context.SaveChangesAsync(ct);

        return Results.Ok(app);
    }

    private static async Task<IResult> DeleteApplicationAsync(
        string applicationId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var app = await context.Applications
            .FirstOrDefaultAsync(a => a.ApplicationId == applicationId, ct);
        if (app == null) return Results.NotFound();

        context.Applications.Remove(app);
        await context.SaveChangesAsync(ct);

        return Results.NoContent();
    }

    private static async Task<IResult> RegisterEndpointAsync(
        string applicationId,
        RegisterEndpointRequest request,
        WebhooksContext context,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        var app = await context.Applications
            .FirstOrDefaultAsync(a => a.ApplicationId == applicationId, ct);
        if (app == null) return Results.NotFound("Application not found");

        if (!Uri.TryCreate(request.CallbackUrl, UriKind.Absolute, out var uri))
            return Results.BadRequest("Invalid callback URL");

        if (!await WebhookSecurity.IsAllowedTargetAsync(request.CallbackUrl, false, ct))
            return Results.BadRequest("Callback URL must be HTTPS and not point to private IP ranges");

        var endpoint = new WebhookEndpoint
        {
            EndpointId = $"ep_{Guid.NewGuid().ToString("N").Substring(0, 12)}",
            ApplicationId = applicationId,
            CallbackUrl = request.CallbackUrl,
            Description = request.Description,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        await context.WebhookEndpoints.AddAsync(endpoint, ct);
        await context.SaveChangesAsync(ct);

        logger.LogInformation("Registered webhook endpoint {EndpointId} for application {ApplicationId}",
            endpoint.EndpointId, applicationId);

        return Results.Created($"/api/webhooks/applications/{applicationId}/endpoints/{endpoint.EndpointId}", EndpointResponse.From(endpoint));
    }

    private static async Task<IResult> ListEndpointsAsync(
        string applicationId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var endpoints = await context.WebhookEndpoints
            .Where(e => e.ApplicationId == applicationId)
            .ToListAsync(ct);
        return Results.Ok(endpoints.Select(EndpointResponse.From));
    }

    private static async Task<IResult> UpdateEndpointAsync(
        string applicationId,
        string endpointId,
        UpdateEndpointRequest request,
        WebhooksContext context,
        CancellationToken ct)
    {
        var endpoint = await context.WebhookEndpoints
            .FirstOrDefaultAsync(e => e.EndpointId == endpointId && e.ApplicationId == applicationId, ct);
        if (endpoint == null) return Results.NotFound();

        if (!string.IsNullOrWhiteSpace(request.CallbackUrl))
        {
            if (!await WebhookSecurity.IsAllowedTargetAsync(request.CallbackUrl, false, ct))
                return Results.BadRequest("Callback URL must be HTTPS and not point to private IP ranges");
            endpoint.CallbackUrl = request.CallbackUrl;
        }
        if (!string.IsNullOrWhiteSpace(request.Description))
            endpoint.Description = request.Description;
        if (request.IsActive.HasValue)
            endpoint.IsActive = request.IsActive.Value;

        endpoint.UpdatedAt = DateTime.UtcNow;
        context.Update(endpoint);
        await context.SaveChangesAsync(ct);

        return Results.Ok(EndpointResponse.From(endpoint));
    }

    private static async Task<IResult> DeleteEndpointAsync(
        string applicationId,
        string endpointId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var endpoint = await context.WebhookEndpoints
            .FirstOrDefaultAsync(e => e.EndpointId == endpointId && e.ApplicationId == applicationId, ct);
        if (endpoint == null) return Results.NotFound();

        context.WebhookEndpoints.Remove(endpoint);
        await context.SaveChangesAsync(ct);

        return Results.NoContent();
    }

    private static async Task<IResult> SubscribeAsync(
        string applicationId,
        SubscribeRequest request,
        WebhooksContext context,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        var app = await context.Applications
            .FirstOrDefaultAsync(a => a.ApplicationId == applicationId, ct);
        if (app == null) return Results.NotFound("Application not found");

        var endpoint = await context.WebhookEndpoints
            .FirstOrDefaultAsync(e => e.EndpointId == request.EndpointId && e.ApplicationId == applicationId, ct);
        if (endpoint == null) return Results.NotFound("Endpoint not found");

        if (request.EventPatterns == null || !request.EventPatterns.Any())
            return Results.BadRequest("At least one event pattern is required");

        var subscriptions = new List<WebhookSubscription>();
        foreach (var pattern in request.EventPatterns)
        {
            var subscription = new WebhookSubscription
            {
                SubscriptionId = $"sub_{Guid.NewGuid().ToString("N").Substring(0, 12)}",
                ApplicationId = applicationId,
                EndpointId = request.EndpointId,
                EventPattern = pattern,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            subscriptions.Add(subscription);
        }

        await context.WebhookSubscriptions.AddRangeAsync(subscriptions, ct);
        await context.SaveChangesAsync(ct);

        logger.LogInformation(
            "Created {Count} subscriptions for application {ApplicationId} to endpoint {EndpointId}",
            subscriptions.Count, applicationId, request.EndpointId);

        return Results.Created($"/api/webhooks/applications/{applicationId}/subscriptions", subscriptions);
    }

    private static async Task<IResult> ListSubscriptionsAsync(
        string applicationId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var subscriptions = await context.WebhookSubscriptions
            .Where(s => s.ApplicationId == applicationId)
            .ToListAsync(ct);
        return Results.Ok(subscriptions);
    }

    private static async Task<IResult> GetSubscriptionAsync(
        string applicationId,
        string subscriptionId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var subscription = await context.WebhookSubscriptions
            .FirstOrDefaultAsync(s => s.SubscriptionId == subscriptionId && s.ApplicationId == applicationId, ct);
        return subscription != null ? Results.Ok(subscription) : Results.NotFound();
    }

    private static async Task<IResult> UpdateSubscriptionAsync(
        string applicationId,
        string subscriptionId,
        UpdateSubscriptionRequest request,
        WebhooksContext context,
        CancellationToken ct)
    {
        var subscription = await context.WebhookSubscriptions
            .FirstOrDefaultAsync(s => s.SubscriptionId == subscriptionId && s.ApplicationId == applicationId, ct);
        if (subscription == null) return Results.NotFound();

        if (!string.IsNullOrWhiteSpace(request.EventPattern))
            subscription.EventPattern = request.EventPattern;
        if (request.IsActive.HasValue)
            subscription.IsActive = request.IsActive.Value;

        subscription.UpdatedAt = DateTime.UtcNow;
        context.Update(subscription);
        await context.SaveChangesAsync(ct);

        return Results.Ok(subscription);
    }

    private static async Task<IResult> UnsubscribeAsync(
        string applicationId,
        string subscriptionId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var subscription = await context.WebhookSubscriptions
            .FirstOrDefaultAsync(s => s.SubscriptionId == subscriptionId && s.ApplicationId == applicationId, ct);
        if (subscription == null) return Results.NotFound();

        context.WebhookSubscriptions.Remove(subscription);
        await context.SaveChangesAsync(ct);

        return Results.NoContent();
    }

    private static async Task<IResult> ListDeliveriesAsync(
        string applicationId,
        int skip = 0,
        int take = 50,
        WebhooksContext context = null!,
        CancellationToken ct = default)
    {
        var deliveries = await context.WebhookDeliveries
            .Where(d => d.ApplicationId == applicationId)
            .OrderByDescending(d => d.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return Results.Ok(deliveries);
    }

    private static async Task<IResult> GetDeliveryAsync(
        string applicationId,
        string deliveryId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var delivery = await context.WebhookDeliveries
            .Include(d => d.Attempts)
            .FirstOrDefaultAsync(d => d.DeliveryId == deliveryId && d.ApplicationId == applicationId, ct);

        if (delivery == null) return Results.NotFound();

        return Results.Ok(new
        {
            delivery.DeliveryId,
            delivery.SubscriptionId,
            delivery.PaymentEventId,
            delivery.ApplicationId,
            delivery.EndpointId,
            delivery.HttpStatusCode,
            delivery.IsSuccessful,
            delivery.AttemptCount,
            delivery.NextRetryAt,
            delivery.LastAttemptAt,
            delivery.CreatedAt,
            Attempts = delivery.Attempts
        });
    }

    private static async Task<IResult> RetryDeliveryAsync(
        string applicationId,
        string deliveryId,
        WebhooksContext context,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        var delivery = await context.WebhookDeliveries
            .FirstOrDefaultAsync(d => d.DeliveryId == deliveryId && d.ApplicationId == applicationId, ct);

        if (delivery == null) return Results.NotFound();

        if (delivery.IsSuccessful)
            return Results.BadRequest("Cannot retry successful delivery");

        // Reset for retry
        delivery.NextRetryAt = DateTime.UtcNow;
        context.Update(delivery);
        await context.SaveChangesAsync(ct);

        logger.LogInformation("Scheduled manual retry for delivery {DeliveryId}", deliveryId);
        return Results.Accepted();
    }

    private static async Task<IResult> IngestEventAsync(
        IngestEventRequest request,
        PaymentEventIngestorService ingestor,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        try
        {
            var paymentEventId = await ingestor.IngestEventAsync(
                request.EventType, request.EventId, request.Payload.GetRawText(), ct);
            return Results.Accepted($"/api/webhooks/events/{paymentEventId}");
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> CreateReplayJobAsync(
        ReplayRequest request,
        ReplayService replay,
        CancellationToken ct)
    {
        try
        {
            var job = await replay.CreateJobAsync(request, ct);
            return Results.Accepted($"/api/webhooks/replay/{job.ReplayJobId}", job);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static async Task<IResult> GetReplayJobAsync(
        string replayJobId,
        WebhooksContext context,
        CancellationToken ct)
    {
        var job = await context.WebhookReplayJobs
            .FirstOrDefaultAsync(j => j.ReplayJobId == replayJobId, ct);
        return job == null ? Results.NotFound() : Results.Ok(job);
    }

    private static async Task<IResult> ListSupportedEventTypesAsync(
        WebhooksContext context,
        CancellationToken ct)
    {
        var eventTypes = await context.WebhookEventTypes
            .Where(e => e.IsEnabled)
            .OrderBy(e => e.EventType)
            .ToListAsync(ct);

        return Results.Ok(eventTypes);
    }
}

// Request/Response DTOs
public record CreateApplicationRequest(string ApplicationId, string Name, string? Description = null);
public record UpdateApplicationRequest(string? Name = null, string? Description = null, bool? IsEnabled = null);
public record RegisterEndpointRequest(string CallbackUrl, string? Description = null);
public record UpdateEndpointRequest(string? CallbackUrl = null, string? Description = null, bool? IsActive = null);
public record SubscribeRequest(string EndpointId, List<string> EventPatterns);
public record UpdateSubscriptionRequest(string? EventPattern = null, bool? IsActive = null);
public record EndpointResponse(
    string EndpointId,
    string ApplicationId,
    string CallbackUrl,
    string? Description,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static EndpointResponse From(WebhookEndpoint e) => new(
        e.EndpointId, e.ApplicationId, e.CallbackUrl, e.Description, e.IsActive, e.CreatedAt, e.UpdatedAt);
}
public record IngestEventRequest(string EventType, string EventId, JsonElement Payload);
