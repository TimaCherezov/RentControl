using MassTransit;

namespace RentControl.ServiceDefaults;

public static class MassTransitRetryExtensions
{
    public static void UseStandardMessageRetry(this IConsumePipeConfigurator endpoint) =>
        endpoint.UseMessageRetry(retry => retry.Intervals(DefaultIntervals));
    
    private static readonly TimeSpan[] DefaultIntervals =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
    ];
}
