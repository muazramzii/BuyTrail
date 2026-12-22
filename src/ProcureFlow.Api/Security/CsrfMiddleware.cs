using System.Security.Cryptography;
using System.Text;
using ProcureFlow.Domain.Common;
using ProcureFlow.Infrastructure.Identity;

namespace ProcureFlow.Api.Security;

/// <summary>Rejects state-changing API calls that did not come from this site.</summary>
public sealed class CsrfMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private readonly HashSet<string> _origins = [.. configuration.GetSection("AllowedOrigins").Get<string[]>() ?? []];

    public async Task InvokeAsync(HttpContext context, CurrentUser user, AuthCookies cookies)
    {
        var request = context.Request;
        if (!request.Path.StartsWithSegments("/api") || HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            await next(context);
            return;
        }
        var origin = request.Headers.Origin.ToString();
        if (origin.Length > 0 && origin != $"{request.Scheme}://{request.Host}" && !_origins.Contains(origin)) throw Rejected();

        // There is no session to protect before login, and its JSON body already rules out a cross-site form.
        if (!request.Path.StartsWithSegments("/api/v1/auth/login"))
        {
            var header = request.Headers[AuthCookies.CsrfHeader].ToString();
            var expected = user.SessionId is { } session ? cookies.CsrfTokenFor(session) : request.Cookies[AuthCookies.Csrf] ?? "";
            if (expected.Length == 0 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header), Encoding.UTF8.GetBytes(expected))) throw Rejected();
        }
        await next(context);
    }

    private static AppException Rejected() => new(ErrorKind.Forbidden, "csrf.rejected", "This request could not be verified. Reload the page and try again.");
}
