using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.Application.Approvals;

public sealed record ApprovalListItem(
    Guid Id, ApprovalDocumentType DocumentType, Guid DocumentId, string DocumentReference, string Title, decimal Amount,
    string? DepartmentName, string StepName, string RequestedBy, DateTimeOffset CreatedAt, DateTimeOffset? PendingSince, byte[] RowVersion);

public sealed record ApprovalStepDto(int Order, string Name, string Role, string? Assignee, ApprovalStepStatus Status, DateTimeOffset? CompletedAt);
public sealed record ApprovalDecisionDto(string StepName, string Actor, ApprovalDecisionKind Kind, string? Reason, DateTimeOffset DecidedAt);

public sealed record ApprovalDto(
    Guid Id, ApprovalDocumentType DocumentType, ApprovalStatus Status, decimal Amount, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt,
    IReadOnlyList<ApprovalStepDto> Steps, IReadOnlyList<ApprovalDecisionDto> Decisions);

public sealed record BudgetImpact(
    int FiscalYear, string DepartmentName, string CategoryName, decimal Allocated, decimal Reserved, decimal Committed, decimal Spent,
    decimal Available, decimal Change, decimal AvailableAfter, bool IsSufficient);

public sealed record ApprovalDetail(
    Guid Id, ApprovalDocumentType DocumentType, Guid DocumentId, string DocumentReference, string Title, decimal Amount, ApprovalStatus Status,
    string? DepartmentName, string RequestedBy, string? RequesterName, DateTimeOffset CreatedAt, DateTimeOffset? PendingSince,
    string? Justification, string Link, BudgetImpact? Budget, IReadOnlyList<ApprovalStepDto> Steps,
    IReadOnlyList<ApprovalDecisionDto> Decisions, bool CanDecide, string? DenyReason, byte[] RowVersion);

public sealed record DecisionRequest(byte[]? RowVersion, string? Reason);

public sealed class ApprovalService(UseCase uc, ApprovalWorkflow workflow, IEnumerable<IApprovalHandler> handlers)
{
    private IAppDbContext Db => uc.Db;
    private ApprovalActor Actor => new(uc.User.UserId, uc.User.Roles);

    /// <summary>Approvals this user can act on right now.</summary>
    public IQueryable<ApprovalInstance> Actionable()
    {
        var me = uc.User.UserId;
        var roles = uc.User.Roles;
        return Db.ApprovalInstances.Where(a => a.Status == ApprovalStatus.Pending
            && a.InitiatorId != me && (a.RequesterId == null || a.RequesterId != me)
            && a.Decisions.All(d => d.ActorId != me)
            && a.Steps.Any(s => s.Status == ApprovalStepStatus.Pending && roles.Contains(s.Role) && (s.AssigneeId == null || s.AssigneeId == me)));
    }

    public async Task<PagedResult<ApprovalListItem>> InboxAsync(ListQuery list, string? type, CancellationToken ct)
    {
        var query = Actionable().AsNoTracking();
        if (Enum.TryParse<ApprovalDocumentType>(type, true, out var documentType)) query = query.Where(a => a.DocumentType == documentType);
        if (list.DepartmentId is { } department) query = query.Where(a => a.DepartmentId == department);
        if (list.Term is { } term) query = query.Where(a => a.DocumentReference.Contains(term) || a.Title.Contains(term));
        return await query.SortBy(list.Sort, "createdAt", new()
        {
            ["createdAt"] = a => a.CreatedAt,
            ["amount"] = a => a.Amount,
            ["reference"] = a => a.DocumentReference
        }).Select(a => new ApprovalListItem(a.Id, a.DocumentType, a.DocumentId, a.DocumentReference, a.Title, a.Amount,
            Db.Departments.Where(d => d.Id == a.DepartmentId).Select(d => d.Name).FirstOrDefault(),
            a.Steps.Where(s => s.Status == ApprovalStepStatus.Pending).Select(s => s.Name).First(),
            Db.Users.Where(u => u.Id == a.InitiatorId).Select(u => u.DisplayName).First(),
            a.CreatedAt, a.Steps.Where(s => s.Status == ApprovalStepStatus.Pending).Select(s => s.ActivatedAt).First(), a.RowVersion))
        .ToPageAsync(list, ct);
    }

    public async Task<ApprovalDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var approval = await Db.ApprovalInstances.AsNoTracking().Include(a => a.Steps).Include(a => a.Decisions)
            .FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw Fail.NotFound("Approval");
        var deny = approval.DenyReason(Actor);
        var involved = approval.Steps.Any(s => s.AssigneeId == uc.User.UserId || (s.AssigneeId == null && uc.User.Is(s.Role)))
            || approval.Decisions.Any(d => d.ActorId == uc.User.UserId) || uc.User.Is(Roles.Auditor);
        if (!involved) throw Fail.NotFound("Approval");

        var dto = await ToDtoAsync(approval, ct);
        var names = await Db.NamesAsync([approval.InitiatorId, approval.RequesterId], ct);
        var department = await Db.Departments.Where(d => d.Id == approval.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        return new ApprovalDetail(approval.Id, approval.DocumentType, approval.DocumentId, approval.DocumentReference, approval.Title,
            approval.Amount, approval.Status, department, names.Of(approval.InitiatorId),
            approval.RequesterId is null ? null : names.Of(approval.RequesterId), approval.CreatedAt, approval.CurrentStep?.ActivatedAt,
            await JustificationAsync(approval, ct), Handler(approval).LinkFor(approval), await BudgetImpactAsync(approval, ct),
            dto.Steps, dto.Decisions, deny is null, deny, approval.RowVersion);
    }

    public Task<ApprovalDetail> DecideAsync(Guid id, ApprovalDecisionKind kind, DecisionRequest request, CancellationToken ct) =>
        uc.RunAsync(async () =>
        {
            await Db.LockAsync<ApprovalInstance>(id, ct);
            var approval = await Db.ApprovalInstances.Include(a => a.Steps).Include(a => a.Decisions)
                .FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw Fail.NotFound("Approval");
            if (approval.DocumentType == ApprovalDocumentType.Payment && !uc.User.Is(Roles.FinanceManager))
                throw Fail.Forbidden("Only a finance manager can decide payments.");
            UseCase.Expect(approval, request.RowVersion);
            approval.Decide(Actor, kind, request.Reason, uc.Now);
            uc.Audit.Event($"approval.{Verb(kind)}", nameof(ApprovalInstance), approval.Id, approval.DocumentReference, request.Reason);
            await Db.SaveChangesAsync(ct);
            await Handler(approval).OnDecidedAsync(approval, kind, request.Reason?.Trim(), ct);
            if (approval.Status == ApprovalStatus.Pending) workflow.NotifyCurrentStep(approval, Handler(approval).LinkFor(approval));
            await Db.SaveChangesAsync(ct);
            return await GetAsync(id, ct);
        }, ct);

    public async Task<IReadOnlyList<ApprovalDto>> ForDocumentAsync(Guid documentId, CancellationToken ct)
    {
        var approvals = await Db.ApprovalInstances.AsNoTracking().Include(a => a.Steps).Include(a => a.Decisions)
            .Where(a => a.DocumentId == documentId).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        var result = new List<ApprovalDto>();
        foreach (var approval in approvals) result.Add(await ToDtoAsync(approval, ct));
        return result;
    }

    private async Task<ApprovalDto> ToDtoAsync(ApprovalInstance a, CancellationToken ct)
    {
        var names = await Db.NamesAsync([.. a.Steps.Select(s => s.AssigneeId), .. a.Decisions.Select(d => (Guid?)d.ActorId)], ct);
        return new ApprovalDto(a.Id, a.DocumentType, a.Status, a.Amount, a.CreatedAt, a.CompletedAt,
            [.. a.Steps.OrderBy(s => s.Order).Select(s => new ApprovalStepDto(s.Order, s.Name, s.Role,
                s.AssigneeId is null ? null : names.Of(s.AssigneeId), s.Status, s.CompletedAt))],
            [.. a.Decisions.OrderBy(d => d.DecidedAt).Select(d => new ApprovalDecisionDto(d.StepName, names.Of(d.ActorId), d.Kind, d.Reason, d.DecidedAt))]);
    }

    private async Task<string?> JustificationAsync(ApprovalInstance a, CancellationToken ct) => a.DocumentType switch
    {
        ApprovalDocumentType.Requisition => await Db.Requisitions.Where(r => r.Id == a.DocumentId).Select(r => r.Justification).FirstOrDefaultAsync(ct),
        ApprovalDocumentType.Award => await Db.Awards.Where(w => w.Id == a.DocumentId).Select(w => w.Reason).FirstOrDefaultAsync(ct),
        ApprovalDocumentType.PurchaseOrder => await Db.PurchaseOrders.Where(o => o.Id == a.DocumentId).Select(o => o.Requisition!.Justification).FirstOrDefaultAsync(ct),
        ApprovalDocumentType.PurchaseOrderAmendment => await Db.PurchaseOrders.Where(o => o.Id == a.DocumentId)
            .SelectMany(o => o.Versions).OrderByDescending(v => v.VersionNo).Select(v => v.ChangeReason).FirstOrDefaultAsync(ct),
        _ => await Db.Invoices.Where(i => i.Id == a.DocumentId).Select(i => i.VarianceAcceptedReason).FirstOrDefaultAsync(ct)
    };

    private async Task<BudgetImpact?> BudgetImpactAsync(ApprovalInstance a, CancellationToken ct)
    {
        if (!uc.User.Can(Permissions.BudgetsView)) return null;
        Guid? allocationId = null;
        var change = 0m;
        switch (a.DocumentType)
        {
            case ApprovalDocumentType.Requisition:
                allocationId = await Db.Requisitions.Where(r => r.Id == a.DocumentId).Select(r => r.BudgetAllocationId).FirstOrDefaultAsync(ct);
                change = a.Status == ApprovalStatus.Pending ? a.Amount : 0;
                break;
            case ApprovalDocumentType.PurchaseOrder:
                {
                    var order = await Db.PurchaseOrders.Where(o => o.Id == a.DocumentId)
                        .Select(o => new { o.BudgetAllocationId, o.Requisition!.ReservedAmount }).FirstOrDefaultAsync(ct);
                    allocationId = order?.BudgetAllocationId;
                    change = a.Status == ApprovalStatus.Pending ? Math.Max(0, a.Amount - (order?.ReservedAmount ?? 0)) : 0;
                    break;
                }
            case ApprovalDocumentType.PurchaseOrderAmendment:
                {
                    var order = await Db.PurchaseOrders.Where(o => o.Id == a.DocumentId)
                        .Select(o => new { o.BudgetAllocationId, Current = o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo).Select(v => v.Total).First() })
                        .FirstOrDefaultAsync(ct);
                    allocationId = order?.BudgetAllocationId;
                    change = a.Status == ApprovalStatus.Pending && order is not null ? a.Amount - order.Current : 0;
                    break;
                }
        }
        if (allocationId is null) return null;
        var b = await Db.BudgetAllocations.AsNoTracking().VisibleTo(uc.User).Include(x => x.Department).Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == allocationId, ct);
        return b is null ? null : new BudgetImpact(b.FiscalYear, b.Department!.Name, b.Category!.Name, b.Allocated, b.Reserved, b.Committed,
            b.Spent, b.Available, change, b.Available - change, b.Available >= change);
    }

    private IApprovalHandler Handler(ApprovalInstance a) => handlers.First(h => h.Handles(a.DocumentType));

    private static string Verb(ApprovalDecisionKind kind) => kind switch
    {
        ApprovalDecisionKind.Approve => "approved",
        ApprovalDecisionKind.Reject => "rejected",
        _ => "returned"
    };
}
