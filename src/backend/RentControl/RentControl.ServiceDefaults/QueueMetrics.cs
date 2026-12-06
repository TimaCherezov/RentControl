using System.Diagnostics.Metrics;

namespace RentControl.ServiceDefaults;

public sealed class QueueMetrics
{
    public const string MeterName = MeterNames.Queue;
    private readonly Meter _meter;

    public Gauge<long> QueueMessages { get; }

    public QueueMetrics(IMeterFactory factory)
    {
        _meter = factory.Create(MeterName);

        QueueMessages = _meter.CreateGauge<long>(
            $"{MeterName}.messages",
            "{message}",
            "Queue length"
        );
    }
}
