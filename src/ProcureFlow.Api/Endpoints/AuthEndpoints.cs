using ProcureFlow.Api.Security;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Identity;
using ProcureFlow.Infrastructure.Identity;
using ProcureFlow.Infrastructure.Seeding;

namespace ProcureFlow.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuth(this IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Authentication");
        auth.MapPost("/login", async (LoginRequest request, AuthService service, AuthCookies cookies, HttpContext http, CancellationToken ct) =>
        {
            cookies.Write(http.Response, await service.LoginAsync(request, http.Request.Headers.UserAgent.ToString(), ct));
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting(AuthSetup.SignInLimit);

        auth.MapPost("/refresh", async (AuthService service, AuthCookies cookies, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                cookies.Write(http.Response, await service.RefreshAsync(http.Request.Cookies[AuthCookies.Refresh], ct));
            }
            catch (Domain.Common.AppException)
            {
                cookies.Clear(http.Response);
                throw;
            }
            return Results.NoContent();
        }).AllowAnonymous();

        auth.MapPost("/logout", async (AuthService service, AuthCookies cookies, CurrentUser user, HttpContext http, CancellationToken ct) =>
        {
            await service.LogoutAsync(http.Request.Cookies[AuthCookies.Refresh], user.SessionId, ct);
            cookies.Clear(http.Response);
            return Results.NoContent();
        }).AllowAnonymous();

        auth.MapGet("/me", (AuthService service, CancellationToken ct) => service.MeAsync(ct)).Requires(Permissions.SignedIn);

        auth.MapPost("/change-password", async (ChangePasswordRequest request, AuthService service, CurrentUser user, CancellationToken ct) =>
        {
            await service.ChangePasswordAsync(request, user.SessionId!.Value, ct);
            return Results.NoContent();
        }).Requires(Permissions.SignedIn);
    }

    /// <summary>Lists demo logins by role for the sign-in page. Mapped only in development, and never returns passwords.</summary>
    public static void MapDemoAccounts(this IEndpointRouteBuilder api) =>
        api.MapGet("/auth/demo-accounts", (DemoSeeder seeder, CancellationToken ct) => seeder.AccountsAsync(ct)).WithTags("Authentication").AllowAnonymous();
}
