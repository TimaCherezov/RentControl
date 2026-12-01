using MassTransit;
using RentControl.Common.IntegrationEvents;
using RentControl.ServiceDefaults;

namespace Realtime.Api.Consumers;

public sealed class OrderChangedFaultConsumer(ILogger<OrderChangedFaultConsumer> logger)
    : IConsumer<Fault<OrderChanged>>
{
    public Task Consume(ConsumeContext<Fault<OrderChanged>> context)
    {
        logger.LogConsumeFault(context, "order-changed", context.Message.Message.BookingId);
        return Task.CompletedTask;
    }
}
