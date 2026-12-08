using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using Webhooks.API;
using Webhooks.API.Events;
using Webhooks.API.Infrastructure;
using Webhooks.API.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<WebhooksContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Webhooks") ?? "Data Source=webhooks.db"));
builder.Services.AddHttpClient("webhooks", c => c.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<EventIngestor>();
builder.Services.AddScoped<IWebhooksRetriever, WebhooksRetriever>();
builder.Services.AddScoped<IWebhooksSender, WebhooksSender>();
builder.Services.AddScoped<IGrantUrlTesterService, GrantUrlTesterService>();
builder.Services.AddScoped<IPaymentStatusService, PaymentStatusService>();
builder.Services.AddAuthentication("Bearer")
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, SimpleTokenAuthHandler>("Bearer", null);
builder.Services.AddAuthorization();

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
    await scope.ServiceProvider.GetRequiredService<WebhooksContext>().Database.EnsureCreatedAsync();

// app.UseAuthentication();
// app.UseAuthorization();

app.MapWebHooksApiV1();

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

