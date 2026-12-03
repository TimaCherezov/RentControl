namespace RentControl.ServiceDefaults.Logging;

public sealed class CorrelationIdDelegatingHandler(ICorrelationIdAccessor correlationIdAccessor)
    : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var correlationId = correlationIdAccessor.CorrelationId;
        if (
            !string.IsNullOrWhiteSpace(correlationId)
            && !request.Headers.Contains(CorrelationConstants.HeaderName)
        )
        {
            request.Headers.TryAddWithoutValidation(CorrelationConstants.HeaderName, correlationId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
