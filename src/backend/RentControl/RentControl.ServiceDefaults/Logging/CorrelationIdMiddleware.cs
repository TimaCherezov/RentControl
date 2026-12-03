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
