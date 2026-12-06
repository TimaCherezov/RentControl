using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace RentControl.ServiceDefaults;

public sealed class QueueMetricsBackgroundService(
    string connectionString,
    string mgmtUrl,
    ILogger<QueueMetricsBackgroundService> logger,
    QueueMetrics metrics
) : BackgroundService
{
    private readonly HttpClient http = CreateClient(connectionString, mgmtUrl);
    private static readonly TimeSpan interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var timer = new PeriodicTimer(interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var queues = await http.GetFromJsonAsync<List<QueueInfo>>(
                    $"api/queues",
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

    private static HttpClient CreateClient(string connectionString, string mgmtUrl)
    {
        var uri = new Uri(connectionString);
        var baseUri = new Uri(mgmtUrl.EndsWith('/') ? mgmtUrl : mgmtUrl + "/");
        var http = new HttpClient { BaseAddress = baseUri };
        http.DefaultRequestHeaders.Authorization = new(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(uri.UserInfo))
        );
        return http;
    }
}
