using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Common;
using ProcureFlow.Infrastructure.Identity;

namespace ProcureFlow.Api.Security;

public static class AuthSetup
{
    public const string SignInLimit = "sign-in";

    public static AuthSettings LoadSettings(IConfiguration configuration, IHostEnvironment environment, string dataPath)
    {
        var settings = configuration.GetSection("Auth").Get<AuthSettings>() ?? new AuthSettings();
        if (settings.SigningKey.Length == 0 && environment.IsDevelopment()) settings.SigningKey = LocalKey(Path.Combine(dataPath, "dev-signing-key.txt"));
        if (settings.SigningKey.Length < 32) throw new InvalidOperationException("Set Auth:SigningKey to a random value of at least 32 characters.");
        if (!settings.SecureCookies && !environment.IsDevelopment()) throw new InvalidOperationException("Auth:SecureCookies can be turned off only in development.");
        return settings;
    }

    public static void AddProcureFlowAuth(this IServiceCollection services, AuthSettings settings, IConfiguration configuration)
    {
        services.AddSingleton<AuthCookies>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = settings.Issuer,
                ValidAudience = settings.Audience,
                IssuerSigningKey = AccessTokenIssuer.Key(settings),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuerSigningKey = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromSeconds(10),
                NameClaimType = JwtRegisteredClaimNames.Sub
            };
            o.Events = new JwtBearerEvents
            {
                OnMessageReceived = c =>
                {
                    c.Token = c.Request.Cookies[AuthCookies.Access];
                    if (string.IsNullOrEmpty(c.Token)) c.NoResult();
                    return Task.CompletedTask;
                },
                OnTokenValidated = async c =>
                {
                    var loaded = Guid.TryParse(c.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
                        && Guid.TryParse(c.Principal?.FindFirst(AccessTokenIssuer.SessionClaim)?.Value, out var sessionId)
                        && await c.HttpContext.RequestServices.GetRequiredService<CurrentUserLoader>().LoadSessionAsync(userId, sessionId, c.HttpContext.RequestAborted);
                    if (!loaded) c.Fail("The session is no longer active.");
                }
            };
        });
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemAuthorizationResultHandler>();
        // An endpoint that declares no permission is closed, not open.
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAssertion(_ => false).Build());

        var perMinute = configuration.GetValue("RateLimits:SignInPerMinute", 20);
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(SignInLimit, c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1) }));
            o.OnRejected = (c, ct) => new ValueTask(Errors.WriteAsync(c.HttpContext, 429, "rate_limited", "Too many attempts. Wait a minute and try again.", null));
        });
    }

    private static string LocalKey(string path)
    {
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        File.WriteAllText(path, key);
        return key;
    }
}

/// <summary>Turns authorization failures into ProblemDetails, the same shape as every other error.</summary>
public sealed class ProblemAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (result.Succeeded)
        {
            await next(context);
            return;
        }
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await Errors.WriteAsync(context, 401, "auth.required", "Sign in to continue.", null);
            return;
        }
        var changePassword = result.AuthorizationFailure?.FailureReasons.Any(r => r.Message == PermissionHandler.PasswordChangeRequired) ?? false;
        await (changePassword
            ? Errors.WriteAsync(context, 403, "auth.password_change_required", "Change your temporary password before continuing.", null)
            : Errors.WriteAsync(context, 403, "forbidden", "You do not have permission to do this.", null));
    }
}
