using NotificationService.Application.Common.Interfaces;

namespace NotificationService.Api.Middleware;

/// <summary>
/// Reads <c>x-correlation-id</c> (forwarded by the gateway) or starts a new one, echoes it on the response, and puts it
/// in the log scope and on every notification the request creates.
/// </summary>
internal sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "x-correlation-id";

    public async Task InvokeAsync(HttpContext context, ICorrelationContext correlation)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        correlation.Set(string.IsNullOrWhiteSpace(incoming) ? Guid.NewGuid().ToString() : incoming);
        context.Response.Headers[HeaderName] = correlation.CorrelationId;

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlation.CorrelationId }))
        {
            await next(context);
        }
    }
}
