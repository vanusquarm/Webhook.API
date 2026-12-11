using System.Text.Json;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Webhooks.API;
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

builder.Services.AddScoped<EventDispatchService>();
builder.Services.AddScoped<PaymentEventIngestorService>();
builder.Services.AddScoped<ReplayService>();
builder.Services.AddScoped<RetentionService>();

var brokerProvider = builder.Configuration["Broker:Provider"]?.Trim().ToLowerInvariant();
var usesExternalBroker = false;

switch (brokerProvider)
{
    case "kafka":
        usesExternalBroker = true;
        var kafkaBootstrapServers = builder.Configuration["Kafka:BootstrapServers"] ?? "localhost:9092";
        var kafkaProducerConfig = new ProducerConfig
        {
            BootstrapServers = kafkaBootstrapServers,
            SecurityProtocol = SecurityProtocol.SaslSsl,
            SaslMechanism = SaslMechanism.ScramSha256,
            SaslUsername = builder.Configuration["Kafka:SaslUsername"],
            SaslPassword = builder.Configuration["Kafka:SaslPassword"],
            SslCaLocation = builder.Configuration["Kafka:SslCaLocation"],
            Acks = Acks.All,
            EnableIdempotence = true,
            LingerMs = 5,
            CompressionType = CompressionType.Snappy
        };
        builder.Services.AddSingleton<IProducer<string, string>>(_ => new ProducerBuilder<string, string>(kafkaProducerConfig).Build());
        builder.Services.AddSingleton<IEventPublisher, KafkaEventPublisher>();
        builder.Services.AddHostedService<KafkaEventDispatchWorker>();
        break;

    case "rabbitmq":
        usesExternalBroker = true;
        builder.Services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();
        builder.Services.AddHostedService<RabbitMqEventDispatchWorker>();
        break;

    default:
        builder.Services.AddHostedService<EventDispatchWorker>();
        break;
}

// Background workers for broker publication, delivery, replay, and retention
if (usesExternalBroker)
    builder.Services.AddHostedService<BrokerOutboxPublisher>();
builder.Services.AddHostedService<WebhookDeliveryWorker>();
builder.Services.AddHostedService<ReplayWorker>();
builder.Services.AddHostedService<RetentionWorker>();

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

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<WebhooksContext>();
    await context.Database.EnsureCreatedAsync();
    await SqliteSchemaCompatibility.EnsureAsync(context);
    
    // Initialize supported event types if not already present
    if (!await context.WebhookEventTypes.AnyAsync())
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
        
        await context.WebhookEventTypes.AddRangeAsync(eventTypes);
        await context.SaveChangesAsync();
    }
}

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapWebhookSubscriptionApi();

if (app.Environment.IsDevelopment())
{
    // app.MapPost("/dev/receiver", async (HttpRequest req, IConfiguration cfg, ILogger<Program> log) =>
    // {
    //     using var reader = new StreamReader(req.Body);
    //     var body = await reader.ReadToEndAsync();
    //     var secret = cfg["Webhooks:DevReceiverSecret"];
    //     var valid = string.IsNullOrEmpty(secret)
    //         || req.Headers["Webhook-Signature"] == WebhookSecurity.Sign(secret, long.Parse(req.Headers["Webhook-Timestamp"]!), body);
    //     log.LogInformation("Webhook {Id} signature valid={Valid}: {Body}", req.Headers["Webhook-Id"], valid, body);
    //     return valid ? Results.Ok() : Results.Unauthorized();
    // });
}

app.Run();
