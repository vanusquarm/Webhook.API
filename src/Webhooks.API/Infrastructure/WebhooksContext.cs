using Microsoft.EntityFrameworkCore;
using Webhooks.API.Model;

namespace Webhooks.API.Infrastructure;

public class WebhooksContext(DbContextOptions<WebhooksContext> options) : DbContext(options)
{
    public DbSet<WebhookSubscription> Subscriptions => Set<WebhookSubscription>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<WebhookSubscription>(e =>
        {
            e.ToTable("Subscriptions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<int>();
        });
    }
}
