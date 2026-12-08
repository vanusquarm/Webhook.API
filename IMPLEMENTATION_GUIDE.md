# Webhook Subscription and Delivery Platform

## Overview

This is a production-ready, scalable webhook subscription and delivery platform supporting multiple independent payment providers. It implements the **Transactional Outbox pattern** to guarantee at-least-once delivery, with exponential backoff retry logic, HMAC signing, and comprehensive delivery tracking.

### Key Features

✅ **Multi-Tenant**: Support multiple applications with independent signing secrets  
✅ **Event Pattern Matching**: Wildcard subscriptions (`status.completed.*`, `status.*.card`)  
✅ **Guaranteed Delivery**: Transactional outbox pattern + idempotency  
✅ **Secure**: HMAC-SHA256 signing, HTTPS enforcement, SSRF protection  
✅ **Reliable**: Exponential backoff + jitter retry, dead-letter handling  
✅ **Scalable**: Independent event dispatch and delivery workers  
✅ **Observable**: Structured logging, delivery history, audit trail  
✅ **Backward Compatible**: Legacy API endpoints still work  

## Architecture

### Event Lifecycle

```
1. Event Ingestion (Provider)
   └─ POST /api/webhooks/events/ingest
      └─ Store in IngestedPaymentEvents table (Outbox)
      └─ Return 202 Accepted immediately

2. Event Dispatch (Background Worker)
   └─ Poll unprocessed IngestedPaymentEvents
   └─ Find matching subscriptions using pattern matching
   └─ Create WebhookDelivery for each subscriber
   └─ Mark PaymentEvent as processed

3. Webhook Delivery (Background Worker)
   └─ Poll pending WebhookDeliveries
   └─ Build signed HMAC-SHA256 request
   └─ POST to subscriber endpoint (30s timeout)
   └─ Record attempt result
   └─ Schedule retry if needed (exponential backoff + jitter)
   └─ Mark delivery complete on 2xx response

4. Failure Handling
   └─ Max retries exceeded (10 attempts)
   └─ Delivery marked as failed
   └─ Available via audit history API
```

### Database Schema

#### Core Entities

**Application**
```
ApplicationId (PK)
Name
SigningSecret
IsEnabled
CreatedAt, UpdatedAt
```

**WebhookEndpoint**
```
EndpointId (PK)
ApplicationId (FK)
CallbackUrl
Description
IsActive
CreatedAt, UpdatedAt
```

**SupportedEventType**
```
EventTypeId (PK)
EventType (e.g., "status.completed.mobilemoney")
Provider (e.g., "mobilemoney")
Outcome (e.g., "completed")
IsEnabled
CreatedAt
```

**WebhookSubscription**
```
SubscriptionId (PK)
ApplicationId (FK)
EndpointId (FK)
EventPattern (e.g., "status.completed.*")
IsActive
CreatedAt, UpdatedAt, DeactivatedAt
```

**IngestedPaymentEvent** (Transactional Outbox)
```
PaymentEventId (PK)
EventId (UK) - Unique for idempotency
EventType
Payload (JSON)
IsProcessed
CreatedAt, ProcessedAt
```

**WebhookDelivery**
```
DeliveryId (PK)
SubscriptionId (FK)
PaymentEventId (FK)
ApplicationId (FK)
EndpointId (FK)
HttpStatusCode
IsSuccessful
AttemptCount
NextRetryAt
LastAttemptAt
CreatedAt
```

**DeliveryAttempt** (Audit Trail)
```
AttemptId (PK)
DeliveryId (FK)
HttpStatusCode
ResponseBody (truncated 2KB)
DurationMs
ErrorMessage
CreatedAt
```

## Event Architecture

### Naming Convention

All events follow the pattern: `status.{outcome}.{provider}`

**Outcomes**: `completed`, `failed`  
**Providers**: `mobilemoney`, `ghipps`, `crypto`, `card`

#### Supported Events

| Event | Description |
|-------|-------------|
| `status.completed.mobilemoney` | Mobile Money payment succeeded |
| `status.failed.mobilemoney` | Mobile Money payment failed |
| `status.completed.ghipps` | GHIPPS payment succeeded |
| `status.failed.ghipps` | GHIPPS payment failed |
| `status.completed.crypto` | Crypto payment succeeded |
| `status.failed.crypto` | Crypto payment failed |
| `status.completed.card` | Card payment succeeded |
| `status.failed.card` | Card payment failed |

### Pattern Matching

Subscriptions support exact and wildcard patterns:

```
status.completed.mobilemoney  # Exact match
status.completed.*            # All completed transactions
status.*.card                 # All card transaction statuses
status.*.*                    # All supported events
```

## API Endpoints

### Application Management

#### Create Application
```
POST /api/webhooks/applications
Content-Type: application/json

{
  "applicationId": "app-001",
  "name": "My Payment App",
  "description": "Optional description"
}

Response: 201 Created
{
  "applicationId": "app-001",
  "name": "My Payment App",
  "signingSecret": "whsec_...",
  "isEnabled": true,
  "createdAt": "2024-12-08T10:00:00Z"
}
```

#### Get Application
```
GET /api/webhooks/applications/{applicationId}

Response: 200 OK
{...}
```

#### Update Application
```
PATCH /api/webhooks/applications/{applicationId}
Content-Type: application/json

{
  "name": "Updated Name",
  "isEnabled": false
}

Response: 200 OK
{...}
```

#### Delete Application
```
DELETE /api/webhooks/applications/{applicationId}

Response: 204 No Content
```

### Webhook Endpoint Management

#### Register Webhook Endpoint
```
POST /api/webhooks/applications/{applicationId}/endpoints
Content-Type: application/json

{
  "callbackUrl": "https://app.example.com/webhooks/payments",
  "description": "Payment notifications"
}

Response: 201 Created
{
  "endpointId": "ep_...",
  "applicationId": "app-001",
  "callbackUrl": "https://app.example.com/webhooks/payments",
  "isActive": true,
  "createdAt": "2024-12-08T10:00:00Z"
}
```

#### List Endpoints
```
GET /api/webhooks/applications/{applicationId}/endpoints

Response: 200 OK
[{...}, {...}]
```

#### Update Endpoint
```
PATCH /api/webhooks/applications/{applicationId}/endpoints/{endpointId}
Content-Type: application/json

{
  "callbackUrl": "https://newurl.example.com/webhooks",
  "isActive": true
}

Response: 200 OK
{...}
```

#### Delete Endpoint
```
DELETE /api/webhooks/applications/{applicationId}/endpoints/{endpointId}

Response: 204 No Content
```

### Subscription Management

#### Subscribe to Events
```
POST /api/webhooks/applications/{applicationId}/subscriptions
Content-Type: application/json

{
  "endpointId": "ep_...",
  "eventPatterns": [
    "status.completed.mobilemoney",
    "status.completed.ghipps",
    "status.*.card"
  ]
}

Response: 201 Created
[
  {
    "subscriptionId": "sub_...",
    "applicationId": "app-001",
    "endpointId": "ep_...",
    "eventPattern": "status.completed.mobilemoney",
    "isActive": true,
    "createdAt": "2024-12-08T10:00:00Z"
  },
  {...}
]
```

#### List Subscriptions
```
GET /api/webhooks/applications/{applicationId}/subscriptions

Response: 200 OK
[{...}, {...}]
```

#### Get Subscription
```
GET /api/webhooks/applications/{applicationId}/subscriptions/{subscriptionId}

Response: 200 OK
{...}
```

#### Update Subscription
```
PATCH /api/webhooks/applications/{applicationId}/subscriptions/{subscriptionId}
Content-Type: application/json

{
  "eventPattern": "status.failed.*",
  "isActive": true
}

Response: 200 OK
{...}
```

#### Unsubscribe
```
DELETE /api/webhooks/applications/{applicationId}/subscriptions/{subscriptionId}

Response: 204 No Content
```

### Delivery History

#### List Deliveries
```
GET /api/webhooks/applications/{applicationId}/deliveries?skip=0&take=50

Response: 200 OK
[
  {
    "deliveryId": "del_...",
    "subscriptionId": "sub_...",
    "paymentEventId": "evt_...",
    "httpStatusCode": 200,
    "isSuccessful": true,
    "attemptCount": 1,
    "createdAt": "2024-12-08T10:00:00Z"
  },
  {...}
]
```

#### Get Delivery Details with Attempts
```
GET /api/webhooks/applications/{applicationId}/deliveries/{deliveryId}

Response: 200 OK
{
  "deliveryId": "del_...",
  "subscriptionId": "sub_...",
  "paymentEventId": "evt_...",
  "httpStatusCode": 200,
  "isSuccessful": true,
  "attemptCount": 1,
  "createdAt": "2024-12-08T10:00:00Z",
  "attempts": [
    {
      "attemptId": "att_...",
      "httpStatusCode": 200,
      "responseBody": "{...}",
      "durationMs": 245,
      "createdAt": "2024-12-08T10:00:00Z"
    }
  ]
}
```

#### Retry Failed Delivery
```
POST /api/webhooks/applications/{applicationId}/deliveries/{deliveryId}/retry

Response: 202 Accepted
```

### Event Ingestion (Provider)

#### Ingest Payment Event
```
POST /api/webhooks/events/ingest
Authorization: Bearer <token>
Content-Type: application/json

{
  "eventType": "status.completed.mobilemoney",
  "eventId": "pay_123456_1702033200000",
  "payload": "{\"paymentId\": \"pay-123\", \"amount\": 100.00, \"currency\": \"USD\"}"
}

Response: 202 Accepted
```

**Note**: 
- `eventId` must be unique per event (used for idempotency)
- `payload` should be JSON string
- Event is stored immediately; dispatch happens asynchronously

### Webhook Request Format

Subscribers receive POST requests with the following format:

```
POST https://app.example.com/webhooks/payments
Content-Type: application/json
X-Webhook-Signature: v1=<hmac-sha256-hex>
X-Webhook-Timestamp: <unix-milliseconds>
X-Webhook-Id: <delivery-id>

{
  "id": "del_...",
  "eventId": "pay_123456_1702033200000",
  "eventType": "status.completed.mobilemoney",
  "timestamp": 1702033200000,
  "attempt": 1,
  "data": "{\"paymentId\": \"pay-123\", \"amount\": 100.00}"
}
```

### Webhook Verification (Consumer)

Consumers should verify the HMAC signature:

```csharp
using System.Security.Cryptography;
using System.Text;

public class WebhookVerifier
{
    public static bool Verify(string signingSecret, string signature, 
        string timestamp, string body)
    {
        var key = Encoding.UTF8.GetBytes(signingSecret);
        var message = $"{timestamp}.{body}";
        var hash = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(message));
        var computed = "v1=" + Convert.ToHexString(hash).ToLowerInvariant();
        
        return computed == signature;
    }
}
```

## Configuration

### appsettings.json

```json
{
  "ConnectionStrings": {
    "Webhooks": "Data Source=webhooks.db"
  },
  "RabbitMQ": {
    "Host": "rabbitmq",
    "Port": 5672,
    "VirtualHost": "/",
    "UserName": "guest",
    "Password": "guest",
    "UseTls": false
  }
}
```

### Environment Variables

```bash
# Database
ConnectionStrings__Webhooks="Data Source=/app/data/webhooks.db"

# RabbitMQ
RabbitMQ__Host="rabbitmq.example.com"
RabbitMQ__Port="5672"
RabbitMQ__UserName="rmq-user"
RabbitMQ__Password="rmq-password"
RabbitMQ__UseTls="true"

# Logging
Logging__LogLevel__Default="Information"
Logging__LogLevel__Webhooks.API="Debug"
```

## Deployment

### Docker Compose

```yaml
services:
  api:
    image: webhook-api:latest
    ports:
      - "5000:8080"
    environment:
      ConnectionStrings__Webhooks: "Data Source=/data/webhooks.db"
      RabbitMQ__Host: "rabbitmq"
    volumes:
      - api-data:/data
    depends_on:
      - rabbitmq
    deploy:
      replicas: 2
      resources:
        limits:
          cpus: '1'
          memory: 512M

  rabbitmq:
    image: rabbitmq:3-management
    ports:
      - "5672:5672"
      - "15672:15672"
    environment:
      RABBITMQ_DEFAULT_USER: "guest"
      RABBITMQ_DEFAULT_PASS: "guest"
    volumes:
      - rabbitmq-data:/var/lib/rabbitmq

volumes:
  api-data:
  rabbitmq-data:
```

### Kubernetes Deployment

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: webhook-api
spec:
  replicas: 2
  selector:
    matchLabels:
      app: webhook-api
  template:
    metadata:
      labels:
        app: webhook-api
    spec:
      containers:
      - name: webhook-api
        image: webhook-api:latest
        ports:
        - containerPort: 8080
        env:
        - name: ConnectionStrings__Webhooks
          value: "Data Source=/data/webhooks.db"
        - name: RabbitMQ__Host
          value: "rabbitmq"
        volumeMounts:
        - name: data
          mountPath: /data
      volumes:
      - name: data
        persistentVolumeClaim:
          claimName: webhook-api-pvc
```

### Scaling Recommendations

| Scale | API | Dispatchers | Delivery Workers |
|-------|-----|-------------|------------------|
| Small | 1 | 1 | 2 |
| Medium | 2-3 | 2-3 | 4-6 |
| Large | 4+ | 4+ | 8+ |
| XLarge | 8+ | 8+ | 16+ |

**Rules**:
- Dispatcher workers: 1 per ~1000 events/sec
- Delivery workers: 2-3x dispatcher count (I/O-bound)
- Use read replicas for subscription queries

## Monitoring & Observability

### Key Metrics

```
webhook_deliveries_total              # Total deliveries
webhook_deliveries_successful         # Successful deliveries
webhook_deliveries_failed             # Failed deliveries
webhook_deliveries_duration_ms        # Delivery latency (histogram)
webhook_delivery_attempts             # Attempts per delivery (histogram)
webhook_events_processed_total        # Events processed
webhook_events_pending                # Pending event dispatch
webhook_deliveries_pending            # Pending delivery retries
```

### Structured Logging

```json
{
  "timestamp": "2024-12-08T10:00:00.000Z",
  "level": "Information",
  "logger": "Webhooks.API.Workers.WebhookDeliveryWorker",
  "message": "Webhook delivery successful",
  "deliveryId": "del_abcdef123456",
  "subscriptionId": "sub_xyz789",
  "endpointId": "ep_123abc",
  "applicationId": "app-001",
  "eventId": "pay_123456_1702033200000",
  "httpStatus": 200,
  "durationMs": 245,
  "attempt": 1
}
```

### Health Checks

```
GET /health
GET /health/ready
GET /health/live
```

## Reliability & Guarantees

### At-Least-Once Delivery

1. **Idempotency**: Events persisted with unique `EventId`
2. **Outbox Pattern**: PaymentEvents table acts as outbox
3. **Independent Deliveries**: Each subscription gets own delivery record
4. **Retry**: Up to 10 attempts over ~24 hours

### Failure Scenarios

| Scenario | Handling |
|----------|----------|
| Provider sends duplicate event | Ignored (EventId uniqueness) |
| Webhook timeout | Retry with exponential backoff |
| Webhook returns 5xx | Retry with exponential backoff |
| Webhook returns 4xx | Fail immediately (no retry) |
| Delivery worker crashes | In-flight delivery marked for retry |
| Database unavailable | Outbox buffers events, retries on recovery |
| Event dispatch worker crashes | Unprocessed events retained, retried on restart |

### Dead-Letter Handling

After 10 failed attempts (max retries), webhooks are marked as failed. Subscribers should:

1. Monitor delivery history via API
2. Set up alerts on failed delivery count
3. Use manual retry API to redeliver after fixing endpoint
4. Implement exponential backoff on consumer side

## Security

### HMAC Verification

All webhooks are signed with HMAC-SHA256. Verify before processing:

```
Signature = "v1=" + hex(HMAC-SHA256(SigningSecret, "{Timestamp}.{Body}"))
```

**Consumer Example**:
```csharp
public static bool VerifyWebhook(string secret, string signature, 
    string timestamp, string body)
{
    var key = Encoding.UTF8.GetBytes(secret);
    var message = $"{timestamp}.{body}";
    var hash = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(message));
    var expected = "v1=" + Convert.ToHexString(hash).ToLowerInvariant();
    return expected == signature;
}
```

### SSRF Protection

- All callback URLs must be HTTPS (HTTP only allowed in development)
- DNS resolution validates hostname
- Private IP ranges blocked (10.0.0.0/8, 192.168.0.0/16, 172.16.0.0/12, 127.0.0.1)
- Localhost allowed in development only

### Secret Rotation

Signing secrets can be rotated without downtime:

1. Generate new secret
2. Applications begin using new secret
3. Platform verifies both old and new secrets temporarily
4. Old secret can be decommissioned after grace period

## Troubleshooting

### Events Not Being Delivered

1. Check if endpoint is active: `PATCH /api/webhooks/applications/{appId}/endpoints/{epId}`
2. Verify event matches subscription pattern: `GET /api/webhooks/event-types`
3. Check delivery history: `GET /api/webhooks/applications/{appId}/deliveries`
4. Review worker logs for errors

### High Failure Rate

1. Check webhook endpoint status (curl test)
2. Review attempt details: `GET /api/webhooks/applications/{appId}/deliveries/{delId}`
3. Verify HMAC verification logic on consumer
4. Check timeout configuration (default 30s)

### Stuck Deliveries

1. Identify stuck delivery: `GET /api/webhooks/applications/{appId}/deliveries`
2. Check NextRetryAt timestamp
3. Manual retry: `POST /api/webhooks/applications/{appId}/deliveries/{delId}/retry`

## Testing

### Integration Tests

```bash
dotnet test Webhooks.API.Tests --configuration Release
```

### Load Testing

```bash
# Start the API
dotnet run

# In another terminal, run load test
k6 run load-test.js
```

### Manual Testing

```bash
# Create application
curl -X POST http://localhost:5000/api/webhooks/applications \
  -H "Content-Type: application/json" \
  -d '{"applicationId": "test-app", "name": "Test App"}'

# Register endpoint
curl -X POST http://localhost:5000/api/webhooks/applications/test-app/endpoints \
  -H "Content-Type: application/json" \
  -d '{"callbackUrl": "https://httpbin.org/post", "description": "Test"}'

# Subscribe
curl -X POST http://localhost:5000/api/webhooks/applications/test-app/subscriptions \
  -H "Content-Type: application/json" \
  -d '{"endpointId": "ep_...", "eventPatterns": ["status.completed.*"]}'

# Ingest event
curl -X POST http://localhost:5000/api/webhooks/events/ingest \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer test-token" \
  -d '{
    "eventType": "status.completed.mobilemoney",
    "eventId": "test-event-1",
    "payload": "{\"amount\": 100}"
  }'

# Check deliveries
curl http://localhost:5000/api/webhooks/applications/test-app/deliveries
```

## Maintenance

### Database Backups

```bash
# SQLite backup
cp webhooks.db webhooks.db.backup

# PostgreSQL backup
pg_dump webhook_database > backup.sql
```

### Monitoring Outbox

```sql
-- Check pending events
SELECT COUNT(*) FROM IngestedPaymentEvents WHERE IsProcessed = 0;

-- Check old unprocessed events
SELECT EventId, CreatedAt FROM IngestedPaymentEvents 
WHERE IsProcessed = 0 AND CreatedAt < datetime('now', '-1 hour');

-- Check pending deliveries
SELECT COUNT(*) FROM WebhookDeliveries 
WHERE IsSuccessful = 0 AND AttemptCount < 10;

-- Check delivery age
SELECT DeliveryId, CreatedAt, AttemptCount FROM WebhookDeliveries 
WHERE IsSuccessful = 0 ORDER BY CreatedAt DESC LIMIT 10;
```

### Performance Tuning

1. **Add indexes** on frequently queried columns
2. **Archive** old delivery records (> 90 days)
3. **Monitor** database query performance
4. **Scale** workers independently based on load
5. **Cache** supported event types (rarely changes)

## Contributing

1. Follow existing code style and patterns
2. Add tests for new features
3. Update documentation
4. Use meaningful commit messages

## License

MIT
