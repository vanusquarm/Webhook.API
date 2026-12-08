using Microsoft.EntityFrameworkCore;
using Webhooks.API.Model;

namespace Webhooks.API.Infrastructure;

public class WebhooksContext(DbContextOptions<WebhooksContext> options) : DbContext(options)
{
    public DbSet<LegacyWebhookSubscription> LegacySubscriptions => Set<LegacyWebhookSubscription>();
    public DbSet<PaymentStatusTracking> PaymentStatuses => Set<PaymentStatusTracking>();

    // New tables
    public DbSet<Application> Applications => Set<Application>();
    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();
    public DbSet<SupportedEventType> SupportedEventTypes => Set<SupportedEventType>();
    public DbSet<ApplicationEventPermission> ApplicationEventPermissions => Set<ApplicationEventPermission>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<IngestedPaymentEvent> IngestedPaymentEvents => Set<IngestedPaymentEvent>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<DeliveryAttempt> DeliveryAttempts => Set<DeliveryAttempt>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Legacy subscription model (kept for backward compatibility)
        b.Entity<LegacyWebhookSubscription>(e =>
        {
            e.ToTable("LegacySubscriptions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<int>();
        });

        b.Entity<PaymentStatusTracking>(e =>
        {
            e.ToTable("PaymentStatusTracking");
            e.HasKey(x => x.Id);
            e.Property(x => x.Provider).HasConversion<int>();
            e.Property(x => x.Status).HasConversion<int>();
            e.HasIndex(x => x.PaymentId);
            e.HasIndex(x => x.MerchantId);
            e.HasIndex(x => x.CorrelationId);
            e.HasIndex(x => new { x.Provider, x.Status });
        });

        // Application
        b.Entity<Application>(e =>
        {
            e.ToTable("Applications");
            e.HasKey(x => x.ApplicationId);
            e.Property(x => x.ApplicationId).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(255);
            e.Property(x => x.SigningSecret).HasMaxLength(500);
            e.HasIndex(x => x.ApplicationId).IsUnique();
            e.HasMany(x => x.Endpoints).WithOne(x => x.Application).HasForeignKey(x => x.ApplicationId);
            e.HasMany(x => x.Subscriptions).WithOne(x => x.Application).HasForeignKey(x => x.ApplicationId);
            e.HasMany(x => x.EventPermissions).WithOne(x => x.Application).HasForeignKey(x => x.ApplicationId);
        });

        // WebhookEndpoint
        b.Entity<WebhookEndpoint>(e =>
        {
            e.ToTable("WebhookEndpoints");
            e.HasKey(x => x.EndpointId);
            e.Property(x => x.EndpointId).HasMaxLength(100);
            e.Property(x => x.ApplicationId).HasMaxLength(100);
            e.Property(x => x.CallbackUrl).HasMaxLength(2000);
            e.HasIndex(x => x.ApplicationId);
            e.HasMany(x => x.Subscriptions).WithOne(x => x.Endpoint).HasForeignKey(x => x.EndpointId);
        });

        // SupportedEventType
        b.Entity<SupportedEventType>(e =>
        {
            e.ToTable("SupportedEventTypes");
            e.HasKey(x => x.EventTypeId);
            e.Property(x => x.EventTypeId).HasMaxLength(100);
            e.Property(x => x.EventType).HasMaxLength(255);
            e.Property(x => x.Provider).HasMaxLength(100);
            e.Property(x => x.Outcome).HasMaxLength(100);
            e.HasIndex(x => x.EventType).IsUnique();
            e.HasMany(x => x.Permissions).WithOne(x => x.EventType).HasForeignKey(x => x.EventTypeId);
        });

        // ApplicationEventPermission
        b.Entity<ApplicationEventPermission>(e =>
        {
            e.ToTable("ApplicationEventPermissions");
            e.HasKey(x => x.PermissionId);
            e.Property(x => x.PermissionId).HasMaxLength(100);
            e.Property(x => x.ApplicationId).HasMaxLength(100);
            e.Property(x => x.EventTypeId).HasMaxLength(100);
            e.HasIndex(x => new { x.ApplicationId, x.EventTypeId }).IsUnique();
        });

        // WebhookSubscription
        b.Entity<WebhookSubscription>(e =>
        {
            e.ToTable("WebhookSubscriptions");
            e.HasKey(x => x.SubscriptionId);
            e.Property(x => x.SubscriptionId).HasMaxLength(100);
            e.Property(x => x.ApplicationId).HasMaxLength(100);
            e.Property(x => x.EndpointId).HasMaxLength(100);
            e.Property(x => x.EventPattern).HasMaxLength(255);
            e.HasIndex(x => x.ApplicationId);
            e.HasIndex(x => x.EndpointId);
            e.HasIndex(x => new { x.ApplicationId, x.IsActive });
            e.HasMany(x => x.Deliveries).WithOne(x => x.Subscription).HasForeignKey(x => x.SubscriptionId);
        });

        // PaymentEvent (Transactional Outbox)
        b.Entity<IngestedPaymentEvent>(e =>
        {
            e.ToTable("IngestedPaymentEvents");
            e.HasKey(x => x.PaymentEventId);
            e.Property(x => x.PaymentEventId).HasMaxLength(100);
            e.Property(x => x.EventId).HasMaxLength(255);
            e.Property(x => x.EventType).HasMaxLength(255);
            e.Property(x => x.Payload).HasColumnType("TEXT");
            e.HasIndex(x => x.EventId).IsUnique();
            e.HasIndex(x => new { x.IsProcessed, x.CreatedAt });
            e.HasMany(x => x.Deliveries).WithOne(x => x.PaymentEvent).HasForeignKey(x => x.PaymentEventId);
        });

        // WebhookDelivery
        b.Entity<WebhookDelivery>(e =>
        {
            e.ToTable("WebhookDeliveries");
            e.HasKey(x => x.DeliveryId);
            e.Property(x => x.DeliveryId).HasMaxLength(100);
            e.Property(x => x.SubscriptionId).HasMaxLength(100);
            e.Property(x => x.PaymentEventId).HasMaxLength(100);
            e.Property(x => x.ApplicationId).HasMaxLength(100);
            e.Property(x => x.EndpointId).HasMaxLength(100);
            e.HasIndex(x => x.SubscriptionId);
            e.HasIndex(x => x.PaymentEventId);
            e.HasIndex(x => x.ApplicationId);
            e.HasIndex(x => new { x.IsSuccessful, x.NextRetryAt });
            e.HasMany(x => x.Attempts).WithOne(x => x.Delivery).HasForeignKey(x => x.DeliveryId);
        });

        // DeliveryAttempt
        b.Entity<DeliveryAttempt>(e =>
        {
            e.ToTable("DeliveryAttempts");
            e.HasKey(x => x.AttemptId);
            e.Property(x => x.AttemptId).HasMaxLength(100);
            e.Property(x => x.DeliveryId).HasMaxLength(100);
            e.Property(x => x.ResponseBody).HasColumnType("TEXT").HasMaxLength(2048);
            e.HasIndex(x => x.DeliveryId);
        });
    }
}
