using System.Reflection;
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
    IEventBusBuilder AddSubscription<TEvent, THandler>(string? eventType = null) 
        where TEvent : class 
        where THandler : class, IEventHandler<TEvent>;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EventRoutingKeyAttribute(string routingKey) : Attribute
{
    public string RoutingKey { get; } = routingKey;
}

public class EventBusBuilder(IServiceCollection services) : IEventBusBuilder
{
    private readonly List<(string eventType, Type? handlerType, Delegate? handler)> _subscriptions = new();

    public IEventBusBuilder AddSubscription<TEvent>(string eventType, Func<TEvent, CancellationToken, Task> handler)
    {
        _subscriptions.Add((eventType, null, handler));
        services.AddSingleton(new EventSubscription<TEvent>(eventType, handler));
        return this;
    }

    public IEventBusBuilder AddSubscription<TEvent, THandler>(string? eventType = null)
        where TEvent : class
        where THandler : class, IEventHandler<TEvent>
    {
        eventType ??= typeof(TEvent).GetCustomAttribute<EventRoutingKeyAttribute>()?.RoutingKey
            ?? typeof(TEvent).Name;
        _subscriptions.Add((eventType, typeof(THandler), null));
        services.AddScoped<THandler>();
        services.AddSingleton(new EventHandlerSubscription(eventType, typeof(TEvent), typeof(THandler)));
        return this;
    }

    public List<(string eventType, Type? handlerType, Delegate? handler)> GetSubscriptions() => _subscriptions;
}

public record EventSubscription<TEvent>(string EventType, Func<TEvent, CancellationToken, Task> Handler);
public record EventHandlerSubscription(string EventType, Type EventType_Clr, Type HandlerType);

public class EventBusHostedService(
    IEventBus eventBus,
    IEnumerable<EventSubscription<dynamic>> subscriptions,
    IEnumerable<EventHandlerSubscription> handlerSubscriptions,
    IServiceProvider serviceProvider,
    ILogger<EventBusHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("Starting event bus");
        
        // Register function-based subscriptions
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
                        await (Task)genericMethod.Invoke(eventBus, new object[] { eventType, handler, ct })!;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error registering subscription");
            }
        }

        // Register handler-based subscriptions
        foreach (var subscription in handlerSubscriptions)
        {
            try
            {
                var subscribeMethod = typeof(EventBusHostedService)
                    .GetMethod(nameof(RegisterHandlerAsync), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .MakeGenericMethod(subscription.EventType_Clr);
                await (Task)subscribeMethod.Invoke(this, new object[] { subscription, ct })!;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error registering handler subscription {HandlerType}", subscription.HandlerType.Name);
            }
        }

        if (eventBus is RabbitMqEventBus rabbitBus)
        {
            await rabbitBus.StartAsync(ct);
        }

        await Task.Delay(Timeout.Infinite, ct);
    }

    private Task RegisterHandlerAsync<TEvent>(EventHandlerSubscription subscription, CancellationToken ct)
        where TEvent : class
    {
        return eventBus.SubscribeAsync<TEvent>(subscription.EventType, async (eventData, token) =>
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            var handler = (IEventHandler<TEvent>)scope.ServiceProvider.GetRequiredService(subscription.HandlerType);
            await handler.HandleAsync(eventData, token);
        }, ct);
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
