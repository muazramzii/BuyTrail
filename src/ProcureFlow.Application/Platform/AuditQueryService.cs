using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;

namespace ProcureFlow.Application.Platform;

public sealed record AuditEventDto(
    long Sequence, Guid Id, DateTimeOffset OccurredAt, Guid? ActorId, string ActorName, string Action, string EntityType, Guid? EntityId,
    string EntityReference, string? Reason, string? ChangesJson, string CorrelationId);

public sealed class AuditQueryService(IAppDbContext db)
{
    public async Task<PagedResult<AuditEventDto>> ListAsync(ListQuery list, string? entityType, string? action, Guid? entityId, string? correlationId, bool signIns, CancellationToken ct) =>
        await Filter(list, entityType, action, entityId, correlationId, signIns).ToPageAsync(list, ct);

    public async Task<IReadOnlyList<AuditEventDto>> ExportAsync(ListQuery list, string? entityType, string? action, bool signIns, CancellationToken ct) =>
        await Filter(list, entityType, action, null, null, signIns).Take(10_000).ToListAsync(ct);

    public async Task<IReadOnlyList<string>> EntityTypesAsync(CancellationToken ct) =>
        await db.AuditEvents.Select(e => e.EntityType).Distinct().OrderBy(t => t).ToListAsync(ct);

    private IQueryable<AuditEventDto> Filter(ListQuery list, string? entityType, string? action, Guid? entityId, string? correlationId, bool signIns)
    {
        var query = db.AuditEvents.AsNoTracking();
        if (!string.IsNullOrEmpty(entityType)) query = query.Where(e => e.EntityType == entityType);
        if (!signIns) query = query.Where(e => !e.Action.StartsWith("auth."));
        if (!string.IsNullOrEmpty(action)) query = query.Where(e => e.Action.StartsWith(action));
        if (entityId is not null) query = query.Where(e => e.EntityId == entityId);
        if (!string.IsNullOrEmpty(correlationId)) query = query.Where(e => e.CorrelationId == correlationId);
        if (list.From is { } from) query = query.Where(e => e.OccurredAt >= from.StartOfDayUtc());
        if (list.To is { } to) query = query.Where(e => e.OccurredAt < to.AddDays(1).StartOfDayUtc());
        if (list.Term is { } term) query = query.Where(e => e.EntityReference.Contains(term) || e.ActorName.Contains(term) || e.Action.Contains(term));
        var ordered = list.Sort == "occurredAt" ? query.OrderBy(e => e.Sequence) : query.OrderByDescending(e => e.Sequence);
        return ordered.Select(e => new AuditEventDto(e.Sequence, e.Id, e.OccurredAt, e.ActorId, e.ActorName, e.Action,
            e.EntityType, e.EntityId, e.EntityReference, e.Reason, e.ChangesJson, e.CorrelationId));
    }
}
