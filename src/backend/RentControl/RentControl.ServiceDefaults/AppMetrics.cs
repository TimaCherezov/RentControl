using System.Diagnostics.Metrics;

namespace RentControl.ServiceDefaults;

public static class AppMetrics
{
    public static readonly Meter Meter = new("RentControl");

    public static readonly Gauge<long> PendingTasks = Meter.CreateGauge<long>(
        "tasks_pending",
        "{task}",
        "Pending tasks"
    );

    public static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>(
        "job_duration_seconds",
        "s",
        "Task duration"
    );

    public static readonly Gauge<long> QueueMessages = Meter.CreateGauge<long>(
        "rabbitmq_queue_messages",
        "{message}",
        "Queue length"
    );
}
