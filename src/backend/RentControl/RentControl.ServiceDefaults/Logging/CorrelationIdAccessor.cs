using Serilog.Context;

namespace RentControl.ServiceDefaults.Logging;

public static class CorrelationConstants
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ServicePropertyName = "service";
    public const string CorrelationIdPropertyName = "correlationId";
}

public interface ICorrelationIdAccessor
{
    string? CorrelationId { get; }

    IDisposable BeginScope(string correlationId);
}

public sealed class AsyncLocalCorrelationIdAccessor : ICorrelationIdAccessor
{
    private static readonly AsyncLocal<string?> CurrentCorrelationId = new();

    public string? CorrelationId => CurrentCorrelationId.Value;

    public IDisposable BeginScope(string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        var previous = CurrentCorrelationId.Value;
        CurrentCorrelationId.Value = correlationId;
        var logScope = LogContext.PushProperty(
            CorrelationConstants.CorrelationIdPropertyName,
            correlationId
        );
        return new Scope(previous, logScope);
    }

    private sealed class Scope(string? previous, IDisposable logScope) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            logScope.Dispose();
            CurrentCorrelationId.Value = previous;
            _disposed = true;
        }
    }
}
