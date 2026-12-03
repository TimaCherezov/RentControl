using Microsoft.AspNetCore.Http;

namespace RentControl.ServiceDefaults.Logging;

public sealed class CorrelationIdMiddleware(
    RequestDelegate next,
    ICorrelationIdAccessor correlationIdAccessor
)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveCorrelationId(context);
        context.TraceIdentifier = correlationId;
        context.Response.Headers[CorrelationConstants.HeaderName] = correlationId;

        using (correlationIdAccessor.BeginScope(correlationId))
        {
            await next(context);
        }
    }

    private static string ResolveCorrelationId(HttpContext context)
    {
        if (
            context.Request.Headers.TryGetValue(CorrelationConstants.HeaderName, out var values)
            && !string.IsNullOrWhiteSpace(values.FirstOrDefault())
        )
        {
            return values.First()!.Trim();
        }

        return Guid.NewGuid().ToString("N");
    }
}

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
