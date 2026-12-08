# Quick Start Guide

## 5-Minute Setup

### 1. Start Dependencies

```bash
# Start RabbitMQ
docker run -d \
  -p 5672:5672 \
  -p 15672:15672 \
  --name rabbitmq \
  rabbitmq:3-management
```

### 2. Build & Run

```bash
cd /workspaces/Webhook.API/src/Webhooks.API
dotnet run
```

API runs on `http://localhost:5000`

### 3. Create Application

```bash
curl -X POST http://localhost:5000/api/webhooks/applications \
  -H "Content-Type: application/json" \
  -d '{
    "applicationId": "app-001",
    "name": "Demo App"
  }'
```

**Response** includes `signingSecret` - save it!

### 4. Register Webhook Endpoint

```bash
# Using ngrok for public URL during testing
# ngrok http 5001

curl -X POST http://localhost:5000/api/webhooks/applications/app-001/endpoints \
  -H "Content-Type: application/json" \
  -d '{
    "callbackUrl": "https://your-public-url/webhooks",
    "description": "My webhook endpoint"
  }'
```

**Response** includes `endpointId`

### 5. Subscribe to Events

```bash
curl -X POST http://localhost:5000/api/webhooks/applications/app-001/subscriptions \
  -H "Content-Type: application/json" \
  -d '{
    "endpointId": "ep_...",
    "eventPatterns": [
      "status.completed.*",
      "status.failed.card"
    ]
  }'
```

### 6. Send Test Event

```bash
curl -X POST http://localhost:5000/api/webhooks/events/ingest \
  -H "Authorization: Bearer test-token" \
  -H "Content-Type: application/json" \
  -d '{
    "eventType": "status.completed.mobilemoney",
    "eventId": "test-123-'$(date +%s)'",
    "payload": "{\"paymentId\": \"pay-001\", \"amount\": 100.00, \"currency\": \"USD\"}"
  }'
```

### 7. Check Delivery Status

```bash
# List deliveries
curl http://localhost:5000/api/webhooks/applications/app-001/deliveries

# Get delivery details with attempts
curl http://localhost:5000/api/webhooks/applications/app-001/deliveries/del_...
```

## Testing Consumer Endpoint

### Using RequestBin or Webhook.site

```bash
# 1. Go to https://webhook.site
# 2. Copy unique URL
# 3. Register as endpoint in step 4
# 4. Send event in step 6
# 5. See webhook delivery in webhook.site dashboard
```

### Local Testing with ngrok

```bash
# Terminal 1: Start local webhook receiver
dotnet run --project SampleWebhookConsumer

# Terminal 2: Expose to public
ngrok http 5001

# Terminal 3: Configure webhook with ngrok URL
# Then send events

# View webhook requests in ngrok UI: http://localhost:4040
```

### Sample Consumer Code

```csharp
// Minimal ASP.NET Core webhook receiver
var builder = WebApplication.CreateBuilder();
var app = builder.Build();

app.MapPost("/webhooks", async (HttpRequest req) =>
{
    var body = await new StreamReader(req.Body).ReadToEndAsync();
    var signature = req.Headers["X-Webhook-Signature"].ToString();
    var timestamp = req.Headers["X-Webhook-Timestamp"].ToString();
    
    // Verify HMAC
    var key = System.Text.Encoding.UTF8.GetBytes("whsec_...");
    var message = $"{timestamp}.{body}";
    var hash = System.Security.Cryptography.HMACSHA256.HashData(
        key, 
        System.Text.Encoding.UTF8.GetBytes(message));
    var expected = "v1=" + Convert.ToHexString(hash).ToLowerInvariant();
    
    if (expected != signature)
        return Results.Unauthorized();
    
    Console.WriteLine($"Received webhook: {body}");
    return Results.Ok();
});

app.Run();
```

## Verify Installation

```bash
# Check if databases created
ls -la *.db

# Check workers running
# Look for logs containing:
# - "EventDispatchWorker started"
# - "WebhookDeliveryWorker started"

# Test API health
curl http://localhost:5000/api/webhooks/event-types
```

## Common Issues

### Database Not Created

```bash
# Manually run migrations
# SQLite auto-creates on first access, check permissions
ls -la src/Webhooks.API/
```

### RabbitMQ Connection Failed

```bash
# Verify RabbitMQ running
docker ps | grep rabbitmq

# Check connection
docker logs rabbitmq
```

### Webhook Not Delivered

1. Check endpoint is HTTPS (not HTTP)
2. Verify endpoint is active: `PATCH /endpoints/{id}`
3. Check event pattern matches: `GET /event-types`
4. Review delivery details: `GET /deliveries/{id}`

### SigningSecret Already Used

Each application gets unique secret on creation. If you lose it, create new application.

## Next Steps

- Read [IMPLEMENTATION_GUIDE.md](./IMPLEMENTATION_GUIDE.md) for complete API reference
- Check [ARCHITECTURE_PROPOSAL.md](./files/ARCHITECTURE_PROPOSAL.md) for design details
- Review [src/Webhooks.API/Model/ApplicationModels.cs](./src/Webhooks.API/Model/ApplicationModels.cs) for data schema
- Explore background workers: [src/Webhooks.API/Workers/WebhookDeliveryWorker.cs](./src/Webhooks.API/Workers/WebhookDeliveryWorker.cs)

## Production Deployment

Before going live:

1. ✅ Set up PostgreSQL or SQL Server (SQLite not recommended for production)
2. ✅ Configure RabbitMQ cluster
3. ✅ Set up monitoring (Prometheus, Grafana)
4. ✅ Configure logging (ELK stack, Application Insights)
5. ✅ Set up backup strategy
6. ✅ Test horizontal scaling
7. ✅ Load test with expected event volume
8. ✅ Document runbooks for common issues

See deployment section in IMPLEMENTATION_GUIDE.md for more details.
