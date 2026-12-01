using MassTransit;
using RentControl.Common.IntegrationEvents;
using RentControl.ServiceDefaults;

namespace Payments.Api.Features.Invoices;

public sealed class OrderCreatedFaultConsumer(ILogger<OrderCreatedFaultConsumer> logger)
    : IConsumer<Fault<OrderCreated>>
{
    public Task Consume(ConsumeContext<Fault<OrderCreated>> context)
    {
        logger.LogConsumeFault(context, "order-created", context.Message.Message.BookingId);
        return Task.CompletedTask;
    }
}
