using MassTransit;

namespace RentControl.ServiceDefaults.Logging;

public interface IMessageHeaderPropagator
{
    void WriteHeaders(SendHeaders headers);

    string? ReadCorrelationId(Headers headers, Guid? fallbackCorrelationId = null);
}

public sealed class CorrelationHeaderPropagator(ICorrelationContext correlationContext)
    : IMessageHeaderPropagator
{
    public void WriteHeaders(SendHeaders headers)
    {
        var correlationId = correlationContext.CorrelationId;
        if (string.IsNullOrWhiteSpace(correlationId))
            return;

        if (!headers.TryGetHeader(CorrelationConstants.HeaderName, out _))
            headers.Set(CorrelationConstants.HeaderName, correlationId);
    }

    public string? ReadCorrelationId(Headers headers, Guid? fallbackCorrelationId = null)
    {
        if (headers.TryGetHeader(CorrelationConstants.HeaderName, out var raw))
        {
            var value = raw?.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return fallbackCorrelationId?.ToString("N");
    }
}
