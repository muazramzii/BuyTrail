using Microsoft.Extensions.Diagnostics.HealthChecks;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.Api;

public sealed class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("The database is not reachable.");
}
