namespace Webhooks.API.Events;

public interface IEventBus
{
    Task PublishAsync(string eventType, object eventData, CancellationToken ct = default);
    Task SubscribeAsync<TEvent>(string eventType, Func<TEvent, CancellationToken, Task> handler, CancellationToken ct = default);
    Task SubscribeAsyncWithHandlerAsync<TEvent>(string eventType, IEventHandler<TEvent> handler, CancellationToken ct = default)
        where TEvent : class;
}
