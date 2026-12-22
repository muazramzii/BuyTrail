using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Identity;
using ProcureFlow.Infrastructure.Files;
using ProcureFlow.Infrastructure.Identity;
using ProcureFlow.Infrastructure.Jobs;
using ProcureFlow.Infrastructure.Persistence;
using ProcureFlow.Infrastructure.Seeding;

namespace ProcureFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, AuthSettings auth, string dataPath)
    {
        var connection = configuration.GetConnectionString("ProcureFlow")
            ?? throw new InvalidOperationException("Set the ConnectionStrings:ProcureFlow setting.");
        services.AddSingleton<TimeProvider, SystemClock>();
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(connection, Configure));
        services.AddScoped<IAppDbContext>(s => s.GetRequiredService<AppDbContext>());
        services.AddScoped<ICommandRunner, CommandRunner>();
        services.AddScoped<CurrentUser>();
        services.AddScoped<ICurrentUser>(s => s.GetRequiredService<CurrentUser>());
        services.AddScoped<CurrentUserLoader>();
        services.AddSingleton(auth);
        services.AddSingleton<IAccessTokenIssuer, AccessTokenIssuer>();
        services.AddSingleton<IFileStore>(new LocalFileStore(Path.Combine(dataPath, "attachments")));
        services.AddScoped<BackgroundJobs>();
        services.AddScoped<DatabaseInitializer>();
        services.AddScoped<DemoSeeder>();

        services.AddIdentityCore<AppUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+'";
                o.Password.RequiredLength = 10;
                o.Password.RequireNonAlphanumeric = false;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();
        return services;
    }

    internal static void Configure(Microsoft.EntityFrameworkCore.Infrastructure.SqlServerDbContextOptionsBuilder sql) =>
        sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery).UseCompatibilityLevel(150).CommandTimeout(30);
}
