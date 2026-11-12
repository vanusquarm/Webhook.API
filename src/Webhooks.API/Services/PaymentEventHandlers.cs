using Webhooks.API.Events;

namespace Webhooks.API.Services;

public class PaymentSucceededEventHandler(
    IPaymentStatusService paymentStatusService,
    IWebhooksSender webhooksSender,
    IWebhooksRetriever retriever,
    ILogger<PaymentSucceededEventHandler> logger) : IEventHandler<PaymentSucceededEvent>
{
    public async Task HandleAsync(PaymentSucceededEvent @event, CancellationToken ct)
    {
        logger.LogInformation(
            "Processing payment succeeded event for {PaymentId} from {Provider}",
            @event.PaymentId, @event.Provider);

        await paymentStatusService.RecordPaymentAsync(@event, ct);

        var subscriptions = await retriever.GetSubscriptionsOfType(Model.WebhookType.PaymentSucceeded);
        if (subscriptions.Any())
        {
            var webhookData = new Model.WebhookData(
                Id: @event.PaymentId,
                Type: "payment.succeeded",
                CreatedAt: @event.OccurredAt,
                Data: new
                {
                    @event.PaymentId,
                    @event.MerchantId,
                    @event.Amount,
                    @event.Currency,
                    Provider = @event.Provider.ToString(),
                    @event.Metadata
                });

            await webhooksSender.SendAll(subscriptions, webhookData);
        }
    }
}

public class PaymentFailedEventHandler(
    IPaymentStatusService paymentStatusService,
    IWebhooksSender webhooksSender,
    IWebhooksRetriever retriever,
    ILogger<PaymentFailedEventHandler> logger) : IEventHandler<PaymentFailedEvent>
{
    public async Task HandleAsync(PaymentFailedEvent @event, CancellationToken ct)
    {
        logger.LogWarning(
            "Processing payment failed event for {PaymentId} from {Provider}: {Reason}",
            @event.PaymentId, @event.Provider, @event.FailureReason);

        await paymentStatusService.RecordPaymentAsync(@event, ct);

        var subscriptions = await retriever.GetSubscriptionsOfType(Model.WebhookType.PaymentFailed);
        if (subscriptions.Any())
        {
            var webhookData = new Model.WebhookData(
                Id: @event.PaymentId,
                Type: "payment.failed",
                CreatedAt: @event.OccurredAt,
                Data: new
                {
                    @event.PaymentId,
                    @event.MerchantId,
                    @event.FailureReason,
                    @event.ErrorCode,
                    Provider = @event.Provider.ToString()
                });

            await webhooksSender.SendAll(subscriptions, webhookData);
        }
    }
}

public class PaymentRefundedEventHandler(
    IPaymentStatusService paymentStatusService,
    IWebhooksSender webhooksSender,
    IWebhooksRetriever retriever,
    ILogger<PaymentRefundedEventHandler> logger) : IEventHandler<PaymentRefundedEvent>
{
    public async Task HandleAsync(PaymentRefundedEvent @event, CancellationToken ct)
    {
        logger.LogInformation(
            "Processing payment refunded event for {PaymentId} from {Provider}",
            @event.PaymentId, @event.Provider);

        await paymentStatusService.RecordPaymentAsync(@event, ct);

        var subscriptions = await retriever.GetSubscriptionsOfType(Model.WebhookType.PaymentRefunded);
        if (subscriptions.Any())
        {
            var webhookData = new Model.WebhookData(
                Id: @event.PaymentId,
                Type: "payment.refunded",
                CreatedAt: @event.OccurredAt,
                Data: new
                {
                    @event.PaymentId,
                    @event.MerchantId,
                    @event.RefundAmount,
                    @event.Currency,
                    Provider = @event.Provider.ToString()
                });

            await webhooksSender.SendAll(subscriptions, webhookData);
        }
    }
}

public class PaymentDisputeCreatedEventHandler(
    IPaymentStatusService paymentStatusService,
    IWebhooksSender webhooksSender,
    IWebhooksRetriever retriever,
    ILogger<PaymentDisputeCreatedEventHandler> logger) : IEventHandler<PaymentDisputeCreatedEvent>
{
    public async Task HandleAsync(PaymentDisputeCreatedEvent @event, CancellationToken ct)
    {
        logger.LogWarning(
            "Processing payment dispute event for {PaymentId} from {Provider}",
            @event.PaymentId, @event.Provider);

        await paymentStatusService.RecordPaymentAsync(@event, ct);

        var subscriptions = await retriever.GetSubscriptionsOfType(Model.WebhookType.PaymentDisputed);
        if (subscriptions.Any())
        {
            var webhookData = new Model.WebhookData(
                Id: @event.PaymentId,
                Type: "payment.dispute.created",
                CreatedAt: @event.OccurredAt,
                Data: new
                {
                    @event.PaymentId,
                    @event.MerchantId,
                    @event.DisputeReason,
                    Provider = @event.Provider.ToString()
                });

            await webhooksSender.SendAll(subscriptions, webhookData);
        }
    }
}
