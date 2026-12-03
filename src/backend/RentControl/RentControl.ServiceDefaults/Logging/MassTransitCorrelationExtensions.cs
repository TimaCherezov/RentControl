using MassTransit;

namespace RentControl.ServiceDefaults.Logging;

public interface IMessageHeaderPropagator
{
    void WriteHeaders(SendHeaders headers);

    string? ReadCorrelationId(Headers headers, Guid? fallbackCorrelationId = null);
}

public sealed class CorrelationHeaderPropagator(ICorrelationIdAccessor correlationIdAccessor)
    : IMessageHeaderPropagator
{
    public void WriteHeaders(SendHeaders headers)
    {
        var correlationId = correlationIdAccessor.CorrelationId;
        if (string.IsNullOrWhiteSpace(correlationId))
            return;

        if (!headers.TryGetHeader(CorrelationConstants.HeaderName, out _))
            headers.Set(CorrelationConstants.HeaderName, correlationId);
    }

    public string? ReadCorrelationId(Headers headers, Guid? fallbackCorrelationId = null)
    {
        if (headers.TryGetHeader(CorrelationConstants.HeaderName, out var raw))
        {
            var value = raw?.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return fallbackCorrelationId?.ToString("N");
    }
}

public sealed class CorrelationPublishFilter<T>(IMessageHeaderPropagator headerPropagator)
    : IFilter<PublishContext<T>>
    where T : class
{
    public Task Send(PublishContext<T> context, IPipe<PublishContext<T>> next)
    {
        headerPropagator.WriteHeaders(context.Headers);
        return next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlationPublish");
}

public sealed class CorrelationSendFilter<T>(IMessageHeaderPropagator headerPropagator)
    : IFilter<SendContext<T>>
    where T : class
{
    public Task Send(SendContext<T> context, IPipe<SendContext<T>> next)
    {
        headerPropagator.WriteHeaders(context.Headers);
        return next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlationSend");
}

public sealed class CorrelationConsumeFilter<T>(
    IMessageHeaderPropagator headerPropagator,
    ICorrelationIdAccessor correlationIdAccessor
) : IFilter<ConsumeContext<T>>
    where T : class
{
    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        var correlationId =
            headerPropagator.ReadCorrelationId(context.Headers, context.CorrelationId)
            ?? Guid.NewGuid().ToString("N");

        using (correlationIdAccessor.BeginScope(correlationId))
        {
            await next.Send(context);
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlationConsume");
}

public static class MassTransitCorrelationExtensions
{
    public static void UseCorrelationId(
        this IBusFactoryConfigurator configurator,
        IRegistrationContext context
    )
    {
        configurator.UsePublishFilter(typeof(CorrelationPublishFilter<>), context);
        configurator.UseSendFilter(typeof(CorrelationSendFilter<>), context);
        configurator.UseConsumeFilter(typeof(CorrelationConsumeFilter<>), context);
    }
}
