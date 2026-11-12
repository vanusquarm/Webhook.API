using Microsoft.EntityFrameworkCore;
using Webhooks.API.Model;

namespace Webhooks.API.Infrastructure;

public class WebhooksContext(DbContextOptions<WebhooksContext> options) : DbContext(options)
{
    public DbSet<WebhookSubscription> Subscriptions => Set<WebhookSubscription>();
    public DbSet<PaymentStatusTracking> PaymentStatuses => Set<PaymentStatusTracking>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<WebhookSubscription>(e =>
        {
            e.ToTable("Subscriptions");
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
    }
}
