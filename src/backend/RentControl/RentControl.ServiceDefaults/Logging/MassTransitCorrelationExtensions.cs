using MassTransit;

namespace RentControl.ServiceDefaults.Logging;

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
