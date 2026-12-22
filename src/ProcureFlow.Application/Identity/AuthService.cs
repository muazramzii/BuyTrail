using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Platform;

namespace ProcureFlow.Application.Identity;

public sealed record LoginRequest(string? Email, string? Password);
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public sealed record AuthTokens(string AccessToken, DateTimeOffset AccessExpiresAt, string RefreshToken, DateTimeOffset RefreshExpiresAt, Guid SessionId);
public sealed record MeDto(
    Guid Id, string Email, string DisplayName, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions, Guid? DepartmentId,
    string? DepartmentName, Guid? SupplierId, string? SupplierName, IReadOnlyList<Guid> ManagedDepartmentIds, bool MustChangePassword);

public interface IAccessTokenIssuer
{
    (string Token, DateTimeOffset ExpiresAt) Issue(AppUser user, Guid sessionId);
}

public sealed class AuthSettings
{
    public string Issuer { get; set; } = "procureflow";
    public string Audience { get; set; } = "procureflow-web";
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 10;
    public int SessionDays { get; set; } = 7;
    public bool SecureCookies { get; set; } = true;
}

public sealed class AuthService(
    IAppDbContext db, UserManager<AppUser> users, IAccessTokenIssuer issuer, AuthSettings settings, AuditTrail audit, ICommandRunner commands,
    ICurrentUser current, TimeProvider clock)
{
    /// <summary>Two tabs can refresh at once. Reuse inside this window is a race, reuse after it is treated as theft.</summary>
    private static readonly TimeSpan ReuseGrace = TimeSpan.FromSeconds(15);
    private static readonly AppUser Nobody = new();
    private static readonly string NobodyHash = new PasswordHasher<AppUser>().HashPassword(Nobody, Guid.NewGuid().ToString());

    private static AppException BadCredentials() => new(ErrorKind.Unauthorized, "auth.invalid_credentials", "The email or password is incorrect.");
    private static AppException SessionEnded() => new(ErrorKind.Unauthorized, "auth.session_ended", "Your session has ended. Sign in again.");

    public async Task<AuthTokens> LoginAsync(LoginRequest request, string userAgent, CancellationToken ct)
    {
        new Validator().Text(request.Email, "email", "Email", 256).Text(request.Password, "password", "Password", 200).ThrowIfInvalid();
        var email = users.NormalizeEmail(request.Email!.Trim());
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        if (id is null)
        {
            // Same work as a real check, so response time does not reveal which emails exist.
            users.PasswordHasher.VerifyHashedPassword(Nobody, NobodyHash, request.Password!);
            throw BadCredentials();
        }
        // A thrown error would roll back the failed attempt, so refusals are returned.
        var (tokens, refusal) = await commands.RunAsync<(AuthTokens?, AppException?)>(() => CheckAsync(id.Value, request.Password!, userAgent, ct), ct);
        return tokens ?? throw refusal!;
    }

    private async Task<(AuthTokens?, AppException?)> CheckAsync(Guid id, string password, string userAgent, CancellationToken ct)
    {
        // One attempt per account at a time, so parallel guesses cannot slip past the lockout.
        await db.LockAsync<AppUser>(id, ct);
        var user = await db.Users.FirstAsync(u => u.Id == id, ct);
        if (await users.IsLockedOutAsync(user))
            return (null, new AppException(ErrorKind.Unauthorized, "auth.locked", "Too many failed attempts. Try again in 15 minutes."));
        if (!await users.CheckPasswordAsync(user, password) || !user.IsActive)
        {
            await users.AccessFailedAsync(user);
            audit.Event("auth.login_failed", "User", user.Id, user.Email!, actorId: user.Id, actorName: user.DisplayName);
            await db.SaveChangesAsync(ct);
            return (null, BadCredentials());
        }

        await users.ResetAccessFailedCountAsync(user);
        var now = clock.GetUtcNow();
        user.LastLoginAt = now;
        var session = new UserSession(user.Id, userAgent, now, now.AddDays(settings.SessionDays));
        db.UserSessions.Add(session);
        audit.Event("auth.login", "User", user.Id, user.Email!, actorId: user.Id, actorName: user.DisplayName);
        var tokens = IssueTokens(user, session, now);
        await db.SaveChangesAsync(ct);
        return (tokens, null);
    }

    public async Task<AuthTokens> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) throw SessionEnded();
        var hash = Hash(refreshToken);
        // The runner rolls back when the action throws, so reuse is reported by value and revoked afterwards.
        var (tokens, reused) = await commands.RunAsync<(AuthTokens?, Guid?)>(async () =>
        {
            var now = clock.GetUtcNow();
            var token = await db.RefreshTokens.Include(t => t.Session).FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (token?.Session is null || !token.Session.IsActive(now)) return (null, null);
            if (token.UsedAt is { } usedAt && now - usedAt > ReuseGrace) return (null, token.SessionId);
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.Session.UserId, ct);
            if (user is not { IsActive: true }) return (null, null);
            if (token.UsedAt is null) token.MarkUsed(now);
            var issued = IssueTokens(user, token.Session, now);
            await db.SaveChangesAsync(ct);
            return (issued, null);
        }, ct);
        if (reused is { } sessionId)
        {
            var session = await db.UserSessions.FirstAsync(s => s.Id == sessionId, ct);
            session.Revoke("Refresh token reuse", clock.GetUtcNow());
            audit.Event("auth.token_reuse", "User", session.UserId, "Session revoked", actorId: session.UserId);
            await db.SaveChangesAsync(ct);
        }
        return tokens ?? throw SessionEnded();
    }

    public async Task LogoutAsync(string? refreshToken, Guid? sessionId, CancellationToken ct)
    {
        if (sessionId is null && !string.IsNullOrEmpty(refreshToken))
        {
            var hash = Hash(refreshToken);
            sessionId = await db.RefreshTokens.Where(t => t.TokenHash == hash).Select(t => (Guid?)t.SessionId).FirstOrDefaultAsync(ct);
        }
        if (sessionId is null) return;
        var session = await db.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null || session.RevokedAt is not null) return;
        session.Revoke("Signed out", clock.GetUtcNow());
        var user = await db.Users.FirstAsync(u => u.Id == session.UserId, ct);
        audit.Event("auth.logout", "User", user.Id, user.Email!, actorId: user.Id, actorName: user.DisplayName);
        await db.SaveChangesAsync(ct);
    }

    public async Task<MeDto> MeAsync(CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == current.UserId, ct);
        var department = await db.Departments.Where(d => d.Id == user.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var supplier = await db.Suppliers.Where(s => s.Id == current.SupplierId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        return new MeDto(user.Id, user.Email!, user.DisplayName, [.. current.Roles.Order()],
            [.. current.Permissions.Where(p => p != Permissions.SignedIn).Order()], user.DepartmentId, department, current.SupplierId, supplier,
            [.. current.ManagedDepartmentIds], user.MustChangePassword);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest request, Guid sessionId, CancellationToken ct)
    {
        new Validator().Text(request.CurrentPassword, "currentPassword", "Current password", 200)
            .Text(request.NewPassword, "newPassword", "New password", 200, min: 10).ThrowIfInvalid();
        await commands.RunAsync(async () =>
        {
            var user = await db.Users.FirstAsync(u => u.Id == current.UserId, ct);
            var result = await users.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword!);
            if (!result.Succeeded)
            {
                var wrong = result.Errors.Any(e => e.Code == "PasswordMismatch");
                throw Fail.Validation(wrong ? "currentPassword" : "newPassword",
                    wrong ? "The current password is incorrect." : string.Join(" ", result.Errors.Select(e => e.Description)));
            }
            user.MustChangePassword = false;
            await RevokeSessionsAsync(user.Id, "Password changed", sessionId, ct);
            audit.Event("auth.password_changed", "User", user.Id, user.Email!);
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    public async Task RevokeSessionsAsync(Guid userId, string reason, Guid? exceptSessionId, CancellationToken ct)
    {
        var sessions = await db.UserSessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != exceptSessionId).ToListAsync(ct);
        foreach (var session in sessions) session.Revoke(reason, clock.GetUtcNow());
    }

    private AuthTokens IssueTokens(AppUser user, UserSession session, DateTimeOffset now)
    {
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        db.RefreshTokens.Add(new RefreshToken(session.Id, Hash(refresh), now));
        var (access, expiresAt) = issuer.Issue(user, session.Id);
        return new AuthTokens(access, expiresAt, refresh, session.ExpiresAt, session.Id);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
