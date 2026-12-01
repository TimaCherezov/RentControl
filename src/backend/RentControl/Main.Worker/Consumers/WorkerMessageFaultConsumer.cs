using MassTransit;
using RentControl.Common.IntegrationEvents;
using RentControl.ServiceDefaults;

namespace Main.Worker.Consumers;

public sealed class WorkerMessageFaultConsumer(ILogger<WorkerMessageFaultConsumer> logger)
    : IConsumer<Fault<InvoiceCreated>>, IConsumer<Fault<PaymentSucceeded>>
{
    public Task Consume(ConsumeContext<Fault<InvoiceCreated>> context)
    {
        logger.LogConsumeFault(context, "invoice-created", context.Message.Message.BookingId);
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<Fault<PaymentSucceeded>> context)
    {
        logger.LogConsumeFault(context, "payment-succeeded", context.Message.Message.BookingId);
        return Task.CompletedTask;
    }
}
