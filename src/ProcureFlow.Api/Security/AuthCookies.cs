using System.Security.Cryptography;
using System.Text;
using ProcureFlow.Application.Identity;

namespace ProcureFlow.Api.Security;

/// <summary>Reads and writes the sign-in cookies. Scripts can read only the CSRF cookie.</summary>
public sealed class AuthCookies(AuthSettings settings)
{
    public const string Access = "pf_at";
    public const string Refresh = "pf_rt";
    public const string Csrf = "pf_csrf";
    public const string CsrfHeader = "X-CSRF-Token";
    private const string RefreshPath = "/api/v1/auth";

    public void Write(HttpResponse response, AuthTokens tokens)
    {
        response.Cookies.Append(Access, tokens.AccessToken, Options(tokens.AccessExpiresAt, "/", true));
        response.Cookies.Append(Refresh, tokens.RefreshToken, Options(tokens.RefreshExpiresAt, RefreshPath, true));
        response.Cookies.Append(Csrf, CsrfTokenFor(tokens.SessionId), Options(tokens.RefreshExpiresAt, "/", false));
    }

    public void Clear(HttpResponse response)
    {
        response.Cookies.Delete(Access, Options(null, "/", true));
        response.Cookies.Delete(Refresh, Options(null, RefreshPath, true));
        response.Cookies.Delete(Csrf, Options(null, "/", false));
    }

    /// <summary>Bound to the session, so a token planted from another login does not validate.</summary>
    public string CsrfTokenFor(Guid sessionId) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.SigningKey), Encoding.UTF8.GetBytes("csrf:" + sessionId)));

    private CookieOptions Options(DateTimeOffset? expires, string path, bool httpOnly) => new()
    {
        HttpOnly = httpOnly,
        Secure = settings.SecureCookies,
        SameSite = SameSiteMode.Strict,
        Path = path,
        Expires = expires,
        IsEssential = true
    };
}
