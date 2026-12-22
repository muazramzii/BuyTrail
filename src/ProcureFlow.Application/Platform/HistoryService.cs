using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;

namespace ProcureFlow.Application.Platform;

public sealed record HistoryItem(string Action, string Actor, string? Reason, DateTimeOffset OccurredAt);

/// <summary>A document's own timeline, drawn from the audit trail without field values. Callers check access first.</summary>
public sealed class HistoryService(IAppDbContext db)
{
    public async Task<IReadOnlyList<HistoryItem>> ForAsync(Guid entityId, CancellationToken ct) =>
        await db.AuditEvents.AsNoTracking().Where(e => e.EntityId == entityId).OrderByDescending(e => e.Sequence)
            .Select(e => new HistoryItem(e.Action, e.ActorName, e.Reason, e.OccurredAt)).Take(200).ToListAsync(ct);
}
