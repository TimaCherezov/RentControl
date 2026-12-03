using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace RentControl.ServiceDefaults.Logging;

public sealed class ServiceNameEnricher(string serviceName) : ILogEventEnricher
{
    private readonly LogEventProperty _serviceProperty = new(
        CorrelationConstants.ServicePropertyName,
        new ScalarValue(serviceName)
    );

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
        logEvent.AddPropertyIfAbsent(_serviceProperty);
}

public sealed class TraceIdEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var activity = Activity.Current;
        if (activity is null || activity.TraceId == default)
            return;

        logEvent.AddPropertyIfAbsent(
            propertyFactory.CreateProperty(
                CorrelationConstants.TraceIdPropertyName,
                activity.TraceId.ToString()
            )
        );
    }
}

public sealed class CorrelationIdEnricher(ICorrelationIdAccessor correlationIdAccessor)
    : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var correlationId = correlationIdAccessor.CorrelationId;
        if (string.IsNullOrWhiteSpace(correlationId))
            return;

        logEvent.AddPropertyIfAbsent(
            propertyFactory.CreateProperty(
                CorrelationConstants.CorrelationIdPropertyName,
                correlationId
            )
        );
    }
}
