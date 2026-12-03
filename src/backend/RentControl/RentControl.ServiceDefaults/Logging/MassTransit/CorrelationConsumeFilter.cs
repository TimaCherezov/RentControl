using MassTransit;

namespace RentControl.ServiceDefaults.Logging;

public sealed class CorrelationConsumeFilter<T>(
    IMessageHeaderPropagator headerPropagator,
    ICorrelationContext correlationContext
) : IFilter<ConsumeContext<T>>
    where T : class
{
    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        var correlationId =
            headerPropagator.ReadCorrelationId(context.Headers, context.CorrelationId)
            ?? Guid.NewGuid().ToString("N");

        using (correlationContext.BeginScope(correlationId))
        {
            await next.Send(context);
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("correlationConsume");
}
