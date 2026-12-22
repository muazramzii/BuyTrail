using ProcureFlow.Domain.Common;

namespace ProcureFlow.Application.Common;

/// <summary>What nearly every use case needs, bundled to keep service constructors readable.</summary>
public sealed class UseCase(IAppDbContext db, ICurrentUser user, ICommandRunner commands, AuditTrail audit, Notifier notify, TimeProvider clock)
{
    public IAppDbContext Db => db;
    public ICurrentUser User => user;
    public Notifier Notify => notify;
    public AuditTrail Audit => audit;
    public DateTimeOffset Now => clock.GetUtcNow();
    public DateOnly Today => Now.ToBusinessDate();

    public Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken ct) => commands.RunAsync(action, ct);

    public Task<T> RunIdempotentAsync<T>(string operation, object request, Func<Task<T>> action, CancellationToken ct) =>
        commands.RunIdempotentAsync(operation, request, action, ct);

    /// <summary>Audits a transition and saves it, so the next event in the same command shows only its own changes.</summary>
    public async Task CommitStepAsync(string action, object entity, string reference, CancellationToken ct, string? reason = null)
    {
        audit.Record(action, entity, reference, reason);
        await db.SaveChangesAsync(ct);
    }

    public static void Expect(Aggregate aggregate, byte[]? rowVersion)
    {
        if (rowVersion is null || rowVersion.Length == 0)
            throw Fail.Validation("rowVersion", "Send the rowVersion you last read.");
        if (!aggregate.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw Fail.Stale();
    }
}

public sealed record VersionedRequest(byte[]? RowVersion);
public sealed record ReasonRequest(byte[]? RowVersion, string? Reason);
public sealed record IdResult(Guid Id, string Reference);
