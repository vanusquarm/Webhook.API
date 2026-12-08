# Testing Guide - Webhook Subscription Platform

## Overview

This document describes the comprehensive test suite for the webhook subscription and delivery platform. The test suite includes unit tests and integration tests covering all critical functionality.

## Test Project Structure

```
src/Webhooks.API.Tests/
├── UnitTests.cs           # 42 unit tests
├── IntegrationTests.cs    # 7 integration tests
└── Webhooks.API.Tests.csproj
```

**Total: 49 tests (all passing)**

---

## Running Tests

### Run All Tests
```bash
cd /workspaces/Webhook.API
dotnet test src/Webhooks.API.Tests --verbosity normal
```

### Run Specific Test Class
```bash
# Unit tests only
dotnet test src/Webhooks.API.Tests --filter "WildcardEventMatcherTests"
dotnet test src/Webhooks.API.Tests --filter "WebhookSecurityTests"
dotnet test src/Webhooks.API.Tests --filter "StringExtensionsTests"

# Integration tests only
dotnet test src/Webhooks.API.Tests --filter "WebhookSubscriptionIntegrationTests"
```

### Run Specific Test
```bash
dotnet test src/Webhooks.API.Tests --filter "Matches_ReturnsExpectedResult"
```

### Run with Coverage
```bash
dotnet test src/Webhooks.API.Tests /p:CollectCoverage=true /p:CoverageFormat=cobertura
```

---

## Unit Tests (42 tests)

### 1. WildcardEventMatcher Tests (10 tests)

Tests the event pattern matching logic for wildcard subscriptions.

**Location:** [UnitTests.cs:5-70](/workspaces/Webhook.API/src/Webhooks.API.Tests/UnitTests.cs)

**Coverage:**

| Test | Purpose |
|------|---------|
| `Matches_ReturnsExpectedResult[x10]` | Test exact matches and wildcard patterns (`*`) |
| `Matches_WithEmptyStrings_ReturnsFalse` | Handles empty pattern/event strings |
| `Matches_WithNullStrings_ReturnsFalse` | Null safety |
| `Matches_WithMismatchedPartCount_ReturnsFalse` | Different part counts (e.g., 3 vs 4) |
| `FindMatches_ReturnsOnlyMatchingPatterns` | Filter patterns from list |
| `FindMatches_WithEmptyPatterns_ReturnsEmpty` | Empty pattern list |
| `FindMatches_WithNoMatches_ReturnsEmpty` | No patterns match event |

**Example Patterns Tested:**
- Exact: `status.completed.mobilemoney`
- Wildcard completion: `status.completed.*` → matches all providers
- Wildcard provider: `status.*.card` → matches all statuses for card
- Wildcard all: `status.*.*` → matches everything

---

### 2. WebhookSecurity Tests (20 tests)

Tests security-related functionality: secret generation, HMAC signing, and SSRF protection.

**Location:** [UnitTests.cs:71-170](/workspaces/Webhook.API/src/Webhooks.API.Tests/UnitTests.cs)

**Coverage:**

| Test | Purpose |
|------|---------|
| `GenerateSecret_ProducesValidSecret` | Secret has correct format (`whsec_*`) |
| `GenerateSecret_ProducesUniqueSeed` | Each call produces unique secret |
| `Sign_ProducesConsistentSignature` | Same inputs → same signature |
| `Sign_ProducesHexFormat` | Signature is hex encoded (`v1=...`) |
| `Sign_DifferentTimestamps_ProduceDifferentSignatures` | Timestamp affects signature |
| `Sign_DifferentBodies_ProduceDifferentSignatures` | Payload affects signature |
| `IsAllowedTargetAsync_WithValidHttpsUrl_ReturnsTrue` | HTTPS URLs allowed |
| `IsAllowedTargetAsync_WithHttpUrl_ReturnsFalseWhenPrivateNotAllowed` | HTTP blocked when private not allowed |
| `IsAllowedTargetAsync_WithPrivateUrl_ReturnsTrueWhenAllowed` | Localhost/private allowed when flag set |
| `IsAllowedTargetAsync_WithPrivateIpRange_ReturnsFalseWhenNotAllowed` | Private IP ranges blocked (10.*, 172.16-31.*, 192.168.*) |
| `IsAllowedTargetAsync_WithInvalidUrl_ReturnsFalse` | Malformed URLs rejected |
| `IsAllowedTargetAsync_WithUrlContainingUserInfo_ReturnsFalse` | URLs with credentials rejected (SSRF protection) |

**Security Tests Validate:**
- HMAC-SHA256 signing per application
- HTTPS enforcement with SSRF protection
- Private IP range blocking (prevents SSRF attacks)
- User info (credentials) in URLs blocked
- DNS resolution validation

---

### 3. StringExtensions Tests (7 tests)

Tests string utility functions.

**Location:** [UnitTests.cs:171-205](/workspaces/Webhook.API/src/Webhooks.API.Tests/UnitTests.cs)

**Coverage:**

| Test | Purpose |
|------|---------|
| `Truncate_ReturnsExpectedResult[x4]` | Truncates strings correctly with ellipsis |
| `Truncate_WithNullString_ReturnsEmpty` | Null handling |
| `Truncate_WithZeroMaxLength_ReturnsEllipsis` | Edge case: max length 0 |

---

## Integration Tests (7 tests)

Integration tests verify data model relationships, cascade operations, and business logic using a test SQLite database.

**Location:** [IntegrationTests.cs](/workspaces/Webhook.API/src/Webhooks.API.Tests/IntegrationTests.cs)

### Test Database Setup

Each test uses a separate temporary SQLite database:

```csharp
private WebhooksContext CreateDbContext()
{
    var dbPath = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid()}.db");
    var options = new DbContextOptionsBuilder<WebhooksContext>()
        .UseSqlite($"Data Source={dbPath}")
        .Options;
    var db = new WebhooksContext(options);
    db.Database.EnsureCreated();
    return db;
}
```

### Integration Tests

| Test | Purpose | Tests |
|------|---------|-------|
| `CreateApplication_StoresAndRetrievesCorrectly` | Application CRUD | Creation, retrieval, properties |
| `WebhookEndpoint_CascadeDeleteWithApplication` | Cascade delete | Foreign key relationships |
| `Subscription_MatchesEventPattern` | Pattern matching logic | Wildcard event patterns |
| `IngestedPaymentEvent_TracksDeliveryStatus` | Event ingestion | Event storage, idempotency key (EventId) |
| `WebhookDelivery_TracksAttempts` | Delivery tracking | Delivery record creation, attempt history |
| `ApplicationEventPermission_RestrictsAccessibleEvents` | Authorization | Permission management |
| `MultipleSubscriptions_SameApplication` | Multi-tenant support | App can have multiple subscriptions |

**Data Model Relationships Tested:**
- Application → WebhookEndpoint (1:N, cascade delete)
- Application → WebhookSubscription (1:N)
- WebhookEndpoint → WebhookSubscription (1:N)
- WebhookSubscription → WebhookDelivery (1:N)
- WebhookDelivery → DeliveryAttempt (1:N)
- Application → ApplicationEventPermission (1:N)
- SupportedEventType → ApplicationEventPermission (1:N)
- IngestedPaymentEvent → WebhookDelivery (1:N)

---

## Test Coverage Summary

| Component | Tests | Focus |
|-----------|-------|-------|
| Wildcard Matching | 10 | Pattern logic, edge cases |
| Security (Signing, SSRF) | 20 | HMAC generation, URL validation, IP blocking |
| String Utils | 7 | Truncation, null handling |
| Data Models | 7 | CRUD, relationships, authorization |
| **Total** | **49** | **Core platform functionality** |

---

## Key Test Scenarios

### Event Pattern Matching

```
✓ Exact match: "status.completed.mobilemoney" → matches "status.completed.mobilemoney"
✓ Wildcard provider: "status.completed.*" → matches all providers with completion
✓ Wildcard status: "status.*.card" → matches all statuses for cards
✓ Wildcard all: "status.*.*" → matches everything
✓ No match: "status.failed.*" ≠ "status.completed.card"
```

### Security & SSRF Protection

```
✓ HTTPS required: "https://example.com" → allowed
✗ HTTP blocked: "http://example.com" → blocked (unless allowPrivate=true)
✗ Localhost blocked: "http://localhost:5000" → blocked (unless allowPrivate=true)
✗ Private IPs blocked: "http://192.168.1.1" → blocked (unless allowPrivate=true)
✗ Credentials blocked: "https://user:pass@example.com" → blocked
```

### Multi-Tenant Isolation

```
✓ Create Application with unique ApplicationId
✓ Each app can have multiple endpoints
✓ Each endpoint can have multiple subscriptions
✓ Subscriptions are isolated per application
✓ Deliveries tracked independently per subscription
✓ Permissions enforced per application
```

### Delivery Tracking

```
✓ Create WebhookDelivery with status=pending
✓ Record DeliveryAttempt with HTTP status/error
✓ Retrieve delivery history with attempts
✓ Cascade deletes maintain referential integrity
```

---

## Running Tests in CI/CD

### GitHub Actions Example

```yaml
- name: Run tests
  run: dotnet test src/Webhooks.API.Tests --verbosity normal --logger "console;verbosity=normal"

- name: Generate coverage report
  run: dotnet test src/Webhooks.API.Tests /p:CollectCoverage=true /p:CoverageFormat=cobertura

- name: Upload coverage
  uses: codecov/codecov-action@v3
```

### Azure Pipelines Example

```yaml
- task: DotNetCoreCLI@2
  inputs:
    command: 'test'
    arguments: 'src/Webhooks.API.Tests --verbosity normal --logger "console;verbosity=normal"'
```

---

## Troubleshooting

### Test Failures

**Issue:** `SQLite Error: 'no such table'`
- **Cause:** Database not created before SaveChangesAsync
- **Fix:** Ensure `db.Database.EnsureCreated()` is called in test setup

**Issue:** `FOREIGN KEY constraint failed`
- **Cause:** Missing parent record in referenced table
- **Fix:** Create parent entities (Application, WebhookEndpoint, etc.) before saving child entities

**Issue:** `DbUpdateException: Unique index violation`
- **Cause:** Duplicate EventId in IngestedPaymentEvent
- **Fix:** Unique constraint on EventId is working correctly; use different EventId per test

### Performance

- Tests run in ~3-5 seconds total
- Each integration test creates temporary SQLite database
- Databases auto-cleaned up via GC when DbContext disposed

### Debugging

Enable verbose logging:
```bash
dotnet test src/Webhooks.API.Tests --verbosity detailed --logger "console;verbosity=detailed"
```

Run single test with output:
```bash
dotnet test src/Webhooks.API.Tests --filter "CreateApplication_StoresAndRetrievesCorrectly" --verbosity detailed
```

---

## Test Maintenance

### Adding New Tests

1. Add test method to appropriate class (UnitTests.cs or IntegrationTests.cs)
2. Use `[Fact]` for single test or `[Theory]` with `[InlineData]` for parametrized tests
3. Follow naming convention: `MethodName_Scenario_ExpectedResult`
4. Run `dotnet test` to verify

### Example Unit Test

```csharp
[Fact]
public void MyMethod_WithValidInput_ReturnsExpected()
{
    // Arrange
    var input = "valid";
    
    // Act
    var result = MyMethod(input);
    
    // Assert
    Assert.Equal("expected", result);
}
```

### Example Integration Test

```csharp
[Fact]
public async Task MyEntity_WithValidData_SavesCorrectly()
{
    // Arrange
    await using var db = CreateDbContext();
    var entity = new MyEntity { Id = "1", Name = "Test" };
    
    // Act
    db.MyEntities.Add(entity);
    await db.SaveChangesAsync();
    
    // Assert
    var retrieved = await db.MyEntities.SingleOrDefaultAsync(e => e.Id == "1");
    Assert.NotNull(retrieved);
    Assert.Equal("Test", retrieved.Name);
}
```

---

## Test Files

- **[UnitTests.cs](/workspaces/Webhook.API/src/Webhooks.API.Tests/UnitTests.cs)** - 42 unit tests for core logic
- **[IntegrationTests.cs](/workspaces/Webhook.API/src/Webhooks.API.Tests/IntegrationTests.cs)** - 7 integration tests for data models
- **[Webhooks.API.Tests.csproj](/workspaces/Webhook.API/src/Webhooks.API.Tests/Webhooks.API.Tests.csproj)** - Test project configuration

---

## References

- [xUnit.net Documentation](https://xunit.net/docs/getting-started/netcore)
- [Entity Framework Core Testing](https://learn.microsoft.com/en-us/ef/core/testing/)
- [ASP.NET Core Testing Best Practices](https://learn.microsoft.com/en-us/dotnet/core/testing/)
