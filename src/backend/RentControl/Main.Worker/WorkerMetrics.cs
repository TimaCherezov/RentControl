using System.Diagnostics.Metrics;
using RentControl.ServiceDefaults;

namespace Main.Worker;

public sealed class WorkerMetrics
{
    public const string MeterName = MeterNames.Worker;
    private readonly Meter _meter;

    public Gauge<long> PendingTasks { get; }
    public Histogram<double> JobDuration { get; }

    public WorkerMetrics(IMeterFactory factory)
    {
        _meter = factory.Create(MeterName);

        PendingTasks = _meter.CreateGauge<long>(
            $"{MeterName}.tasks.pending",
            "{task}",
            "Pending tasks"
        );
        JobDuration = _meter.CreateHistogram<double>(
            $"{MeterName}.job.duration",
            "s",
            "Task duration"
        );
    }
}
