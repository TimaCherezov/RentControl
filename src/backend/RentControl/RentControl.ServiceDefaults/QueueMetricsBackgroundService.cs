using System.Net.Http.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RentControl.ServiceDefaults;

public sealed class QueueMetricsBackgroundService(
    ILogger<QueueMetricsBackgroundService> logger,
    QueueMetrics metrics,
    IHttpClientFactory httpFactory
) : BackgroundService
{
    public const string ClientName = "rabbitmq-metrics";
    private static readonly TimeSpan interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var http = httpFactory.CreateClient(ClientName);

                var queues = await http.GetFromJsonAsync<List<QueueInfo>>(
                    "api/queues",
                    stoppingToken
                );
                if (queues is null)
                    continue;

                foreach (var q in queues)
                    metrics.QueueMessages.Record(
                        q.Messages,
                        new KeyValuePair<string, object?>("queue", q.Name)
                    );
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, $"Failed to get RabbitMQ queue lengths.");
            }
        }
    }

    private sealed record QueueInfo(string Name, long Messages);
}
