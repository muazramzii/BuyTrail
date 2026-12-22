using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Application.Sourcing;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.Infrastructure.Jobs;

/// <summary>Entry points for Hangfire. Each run gets its own scope and acts as the system user.</summary>
public sealed class BackgroundJobs(OutboxDispatcher outbox, RfqService rfqs, AppDbContext db, TimeProvider clock)
{
    [AutomaticRetry(Attempts = 3)]
    [JobDisplayName("Deliver queued notifications")]
    public async Task DeliverOutboxAsync(CancellationToken ct)
    {
        OutboxSignal.Reset();
        while (await outbox.DispatchAsync(ct) > 0) { }
    }

    [DisableConcurrentExecution(60)]
    [JobDisplayName("Close RFQs past their deadline")]
    public Task CloseExpiredRfqsAsync(CancellationToken ct) => rfqs.CloseExpiredAsync(ct);

    [DisableConcurrentExecution(60)]
    [JobDisplayName("Remove expired sessions and old idempotency keys")]
    public async Task CleanUpAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().AddDays(-30);
        await db.UserSessions.Where(s => s.ExpiresAt < cutoff).ExecuteDeleteAsync(ct);
        await db.IdempotencyRecords.Where(r => r.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}

/// <summary>Queues a delivery right after a commit. The recurring job picks up anything this misses.</summary>
public sealed class OutboxSignal(IBackgroundJobClient jobs, ILogger<OutboxSignal> log) : IOutboxSignal
{
    private static int _queued;

    internal static void Reset() => Interlocked.Exchange(ref _queued, 0);

    public void Pulse()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        try
        {
            jobs.Enqueue<BackgroundJobs>(j => j.DeliverOutboxAsync(CancellationToken.None));
        }
        catch (Exception ex)
        {
            Reset();
            log.LogWarning(ex, "Could not queue notification delivery. The recurring job will deliver it.");
        }
    }
}

/// <summary>Used when background jobs are switched off, as in tests.</summary>
public sealed class SilentOutboxSignal : IOutboxSignal
{
    public void Pulse() { }
}
