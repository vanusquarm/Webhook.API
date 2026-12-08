using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Webhooks.API.Events;
using Webhooks.API.Extensions;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;
using Webhooks.API.Services;

namespace Webhooks.API;

public static class WebHooksApi
{
    public static RouteGroupBuilder MapWebHooksApiV1(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/webhooks");

        api.MapGet("/", async (WebhooksContext context, ClaimsPrincipal user) =>
        {
            var userId = user.GetUserId();
            var data = await context.LegacySubscriptions.Where(s => s.UserId == userId).ToListAsync();
            return TypedResults.Ok((object)data);
        });

        api.MapGet("/{id:int}", async Task<Results<Ok<LegacyWebhookSubscription>, NotFound<string>>> (
            WebhooksContext context,
            ClaimsPrincipal user,
            int id) =>
        {
            var userId = user.GetUserId();
            var subscription = await context.LegacySubscriptions
                .Where(s => s.Id == id && s.UserId == userId)
                .FirstOrDefaultAsync();
            if (subscription != null)
            {
                return TypedResults.Ok(subscription);
            }
            return TypedResults.NotFound($"Subscriptions {id} not found");
        });

        api.MapPost("/", async Task<Results<Created, BadRequest<string>>> (
            WebhookSubscriptionRequest request,
            IGrantUrlTesterService grantUrlTester,
            WebhooksContext context,
            ClaimsPrincipal user) =>
        {
            var grantOk = await grantUrlTester.TestGrantUrl(request.Url, request.GrantUrl, request.Token ?? string.Empty);

            if (grantOk)
            {
                var subscription = new LegacyWebhookSubscription()
                {
                    Date = DateTime.UtcNow,
                    DestUrl = request.Url,
                    Token = request.Token,
                    Type = Enum.Parse<WebhookType>(request.Event, ignoreCase: true),
                    UserId = user.GetUserId()
                };

                context.Add(subscription);
                await context.SaveChangesAsync();

                return TypedResults.Created($"/api/webhooks/{subscription.Id}");
            }
            else
            {
                return TypedResults.BadRequest($"Invalid grant URL: {request.GrantUrl}");
            }
        });

        api.MapDelete("/{id:int}", async Task<Results<Accepted, NotFound<string>>> (
            WebhooksContext context,
            ClaimsPrincipal user,
            int id) =>
        {
            var userId = user.GetUserId();
            var subscription = await context.LegacySubscriptions
                .Where(s => s.Id == id && s.UserId == userId)
                .FirstOrDefaultAsync();

            if (subscription != null)
            {
                context.Remove(subscription);
                await context.SaveChangesAsync();
                return TypedResults.Accepted($"/api/webhooks/{subscription.Id}");
            }

            return TypedResults.NotFound($"Subscriptions {id} not found");
        });

        api.MapPost("/publish", async Task<Results<Accepted, BadRequest<string>>> (
            PublishEventRequest request,
            IEventBus eventBus,
            CancellationToken ct) =>
        {
            var eventType = request.EventType?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(eventType) || !eventType.StartsWith("payment.") || eventType.Length == "payment.".Length)
            {
                return TypedResults.BadRequest("EventType must be a routing key starting with 'payment.' (e.g. payment.succeeded)");
            }

            if (request.Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                return TypedResults.BadRequest("Payload is required");
            }

            await eventBus.PublishAsync(eventType, request.Payload, ct);
            return TypedResults.Accepted($"/api/webhooks/publish/{eventType}");
        }).RequireAuthorization();

        return api;
    }
}

public record PublishEventRequest(string EventType, JsonElement Payload);
