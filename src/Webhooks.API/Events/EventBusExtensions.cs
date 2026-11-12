using RabbitMQ.Client;
using Webhooks.API.Events;

namespace Webhooks.API;

public static class EventBusExtensions
{
    public static IEventBusBuilder AddRabbitMqEventBus(this IServiceCollection services, string name)
    {
        services.AddSingleton<IEventBus, RabbitMqEventBus>();
        services.AddHostedService<EventBusHostedService>();
        return new EventBusBuilder(services);
    }
}

public interface IEventBusBuilder
{
    IEventBusBuilder AddSubscription<TEvent>(string eventType, Func<TEvent, CancellationToken, Task> handler);
}

public class EventBusBuilder(IServiceCollection services) : IEventBusBuilder
{
    private readonly List<(string eventType, Delegate handler)> _subscriptions = new();

    public IEventBusBuilder AddSubscription<TEvent>(string eventType, Func<TEvent, CancellationToken, Task> handler)
    {
        _subscriptions.Add((eventType, handler));
        services.AddSingleton(new EventSubscription<TEvent>(eventType, handler));
        return this;
    }

    public List<(string eventType, Delegate handler)> GetSubscriptions() => _subscriptions;
}

public record EventSubscription<TEvent>(string EventType, Func<TEvent, CancellationToken, Task> Handler);

public class EventBusHostedService(
    IEventBus eventBus,
    IEnumerable<dynamic> subscriptions,
    ILogger<EventBusHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("Starting event bus");
        
        foreach (var subscription in subscriptions)
        {
            try
            {
                var eventType = subscription.EventType;
                var handler = subscription.Handler;
                
                var subscribeMethod = eventBus.GetType()
                    .GetMethods()
                    .FirstOrDefault(m => m.Name == "SubscribeAsync" && m.IsGenericMethodDefinition);
                
                if (subscribeMethod != null)
                {
                    var eventTypeArg = handler.GetType().GetGenericArguments().FirstOrDefault();
                    if (eventTypeArg != null)
                    {
                        var genericMethod = subscribeMethod.MakeGenericMethod(eventTypeArg);
                        await (Task)genericMethod.Invoke(eventBus, new object[] { eventType, handler })!;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error registering subscription");
            }
        }

        if (eventBus is RabbitMqEventBus rabbitBus)
        {
            await rabbitBus.StartAsync(ct);
        }

        await Task.Delay(Timeout.Infinite, ct);
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        if (eventBus is RabbitMqEventBus rabbitBus)
        {
            await rabbitBus.StopAsync(ct);
        }
        await base.StopAsync(ct);
    }
}
