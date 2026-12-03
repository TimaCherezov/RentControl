using MassTransit;

namespace RentControl.ServiceDefaults.Logging;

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
