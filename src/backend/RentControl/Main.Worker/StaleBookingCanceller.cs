namespace Main.Worker;

public sealed class StaleBookingCanceller(
    IServiceScopeFactory scopeFactory,
    ILogger<StaleBookingCanceller> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<StaleBookingProcessor>();
                await processor.ProcessAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Ошибка периодической проверки зависших броней");
            }
        }
    }
}
