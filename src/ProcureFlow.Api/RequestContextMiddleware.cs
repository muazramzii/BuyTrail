using System.Text.RegularExpressions;
using ProcureFlow.Infrastructure.Identity;

namespace ProcureFlow.Api;

/// <summary>Gives each request a correlation ID, picks up its idempotency key and sets security headers.</summary>
public sealed partial class RequestContextMiddleware(RequestDelegate next, ILogger<RequestContextMiddleware> log)
{
    private const string Policy = "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; connect-src 'self' ws: wss:; "
        + "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public async Task InvokeAsync(HttpContext context, CurrentUser user)
    {
        var supplied = context.Request.Headers["X-Correlation-Id"].ToString();
        if (SafeId().IsMatch(supplied)) user.CorrelationId = supplied;
        user.IdempotencyKey = context.Request.Headers["Idempotency-Key"].ToString() is { Length: > 0 } key ? key : null;

        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Correlation-Id"] = user.CorrelationId;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "same-origin";
            headers.ContentSecurityPolicy = Policy;
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            if (context.Request.Path.StartsWithSegments("/api")) headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
        using (log.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = user.CorrelationId })) await next(context);
    }

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex SafeId();
}
