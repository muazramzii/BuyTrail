using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Security;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.Infrastructure.Seeding;

/// <summary>Applies migrations and creates the roles and, on an empty system, the first administrator.</summary>
public sealed class DatabaseInitializer(
    AppDbContext db, RoleManager<IdentityRole<Guid>> roles, UserManager<AppUser> users, IConfiguration configuration, TimeProvider clock,
    ILogger<DatabaseInitializer> log)
{
    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);

    public async Task EnsureBaselineAsync(CancellationToken ct)
    {
        foreach (var role in Roles.All)
            if (!await roles.RoleExistsAsync(role)) Require(await roles.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() }));

        var (email, password) = (configuration["Bootstrap:AdminEmail"], configuration["Bootstrap:AdminPassword"]);
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || await db.Users.AnyAsync(ct)) return;
        var admin = new AppUser { Email = email, UserName = email, DisplayName = "Administrator", CreatedAt = clock.GetUtcNow(), MustChangePassword = true };
        Require(await users.CreateAsync(admin, password));
        Require(await users.AddToRoleAsync(admin, Roles.Admin));
        log.LogInformation("Created the first administrator account.");
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
