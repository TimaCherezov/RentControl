using MassTransit;

namespace RentControl.ServiceDefaults.Logging;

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
