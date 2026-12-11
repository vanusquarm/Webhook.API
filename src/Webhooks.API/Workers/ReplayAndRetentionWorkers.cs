using Webhooks.API.Infrastructure;
using Webhooks.API.Services;

namespace Webhooks.API.Workers;

public class ReplayWorker(IServiceScopeFactory scopeFactory, ILogger<ReplayWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var replay = scope.ServiceProvider.GetRequiredService<ReplayService>();
                await replay.ExecutePendingJobsAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Replay worker failed");
            }

            await Task.Delay(PollInterval, ct);
        }
    }
}

public class RetentionWorker(IServiceScopeFactory scopeFactory, ILogger<RetentionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RunInterval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await RunOnceAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(RunInterval, ct);
                await RunOnceAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Retention worker failed");
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var retention = scope.ServiceProvider.GetRequiredService<RetentionService>();
        await retention.ApplyRetentionAsync(ct);
    }
}
