using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Webhooks.API;
using Webhooks.API.Events;
using Webhooks.API.Extensions;
using Webhooks.API.Infrastructure;
using Webhooks.API.Model;
using Webhooks.API.Services;
using Webhooks.API.Workers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<WebhooksContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Webhooks") ?? "Data Source=webhooks.db"));
builder.Services.AddHttpClient("webhooks", c => c.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

// Legacy services (for backward compatibility)
builder.Services.AddScoped<EventIngestor>();
builder.Services.AddScoped<IWebhooksRetriever, WebhooksRetriever>();
builder.Services.AddScoped<IWebhooksSender, WebhooksSender>();
builder.Services.AddScoped<IGrantUrlTesterService, GrantUrlTesterService>();
builder.Services.AddScoped<IPaymentStatusService, PaymentStatusService>();

// New subscription platform services
builder.Services.AddScoped<EventDispatchService>();
builder.Services.AddScoped<PaymentEventIngestorService>();

// Background workers for event dispatch and delivery
builder.Services.AddHostedService<EventDispatchWorker>();
builder.Services.AddHostedService<WebhookDeliveryWorker>();

builder.Services.AddAuthentication("Bearer")
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, SimpleTokenAuthHandler>("Bearer", null);
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Bearer", policy =>
        policy.AddAuthenticationSchemes("Bearer").RequireAuthenticatedUser());
});
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddApiValidation();

builder.Services.AddSingleton<IConnectionFactory>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>().GetSection("RabbitMQ");
    var host = cfg["Host"] ?? "localhost";
    var useTls = bool.Parse(cfg["UseTls"] ?? "false");
    return new ConnectionFactory
    {
        HostName = host,
        VirtualHost = cfg["VirtualHost"] ?? "/",
        Port = int.Parse(cfg["Port"] ?? "5672"),
        UserName = cfg["UserName"] ?? "guest",
        Password = cfg["Password"] ?? "guest",
        Ssl = new SslOption { Enabled = useTls, ServerName = host }
    };
});

builder.Services
    .AddRabbitMqEventBus("eventbus")
    .AddSubscription<PaymentSucceededEvent, PaymentSucceededEventHandler>()
    .AddSubscription<PaymentFailedEvent, PaymentFailedEventHandler>()
    .AddSubscription<PaymentRefundedEvent, PaymentRefundedEventHandler>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<WebhooksContext>();
    await context.Database.EnsureCreatedAsync();
    
    // Initialize supported event types if not already present
    if (!await context.SupportedEventTypes.AnyAsync())
    {
        var eventTypes = new[]
        {
            new SupportedEventType { EventTypeId = "evt_completed_mm", EventType = "status.completed.mobilemoney", Provider = "mobilemoney", Outcome = "completed" },
            new SupportedEventType { EventTypeId = "evt_completed_ghipps", EventType = "status.completed.ghipps", Provider = "ghipps", Outcome = "completed" },
            new SupportedEventType { EventTypeId = "evt_completed_crypto", EventType = "status.completed.crypto", Provider = "crypto", Outcome = "completed" },
            new SupportedEventType { EventTypeId = "evt_completed_card", EventType = "status.completed.card", Provider = "card", Outcome = "completed" },
            new SupportedEventType { EventTypeId = "evt_failed_mm", EventType = "status.failed.mobilemoney", Provider = "mobilemoney", Outcome = "failed" },
            new SupportedEventType { EventTypeId = "evt_failed_ghipps", EventType = "status.failed.ghipps", Provider = "ghipps", Outcome = "failed" },
            new SupportedEventType { EventTypeId = "evt_failed_crypto", EventType = "status.failed.crypto", Provider = "crypto", Outcome = "failed" },
            new SupportedEventType { EventTypeId = "evt_failed_card", EventType = "status.failed.card", Provider = "card", Outcome = "failed" },
        };
        
        await context.SupportedEventTypes.AddRangeAsync(eventTypes);
        await context.SaveChangesAsync();
    }
}

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

// Map legacy API (for backward compatibility)
app.MapWebHooksApiV1();

// Map new subscription API
app.MapWebhookSubscriptionApi();

if (app.Environment.IsDevelopment())
{
    app.MapPost("/dev/receiver", async (HttpRequest req, IConfiguration cfg, ILogger<Program> log) =>
    {
        using var reader = new StreamReader(req.Body);
        var body = await reader.ReadToEndAsync();
        var secret = cfg["Webhooks:DevReceiverSecret"];
        var valid = string.IsNullOrEmpty(secret)
            || req.Headers["Webhook-Signature"] == WebhookSecurity.Sign(secret, long.Parse(req.Headers["Webhook-Timestamp"]!), body);
        log.LogInformation("Webhook {Id} signature valid={Valid}: {Body}", req.Headers["Webhook-Id"], valid, body);
        return valid ? Results.Ok() : Results.Unauthorized();
    });
}

app.Run();
