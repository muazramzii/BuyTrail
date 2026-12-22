using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Budgets;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Platform;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Security;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Requisitions;

public sealed record RequisitionListItem(
    Guid Id, string Reference, string Title, string DepartmentName, string CategoryName, string RequesterName, decimal Total,
    RequisitionStatus Status, DateOnly RequiredDate, DateTimeOffset CreatedAt, DateTimeOffset? SubmittedAt);

public sealed record RequisitionLineDto(
    Guid Id, int LineNo, string Description, string? Specification, decimal Quantity, Guid UnitId, string UnitCode,
    decimal UnitPrice, decimal TaxRate, decimal NetAmount, decimal TaxAmount);

public sealed record LinkedDocument(string Type, Guid Id, string Reference, string Status, decimal? Amount, DateTimeOffset At);
public sealed record SnapshotDto(int RevisionNo, decimal Total, DateTimeOffset SubmittedAt);

public sealed record RequisitionDto(
    Guid Id, string Reference, string Title, Guid DepartmentId, string DepartmentName, Guid CostCentreId, string CostCentreName,
    Guid CategoryId, string CategoryName, Guid RequesterId, string RequesterName, DateOnly RequiredDate, string Justification,
    RequisitionStatus Status, string? StatusReason, decimal Subtotal, decimal TaxTotal, decimal Total, decimal ReservedAmount, int RevisionNo,
    DateTimeOffset CreatedAt, DateTimeOffset? SubmittedAt, DateTimeOffset? ApprovedAt, IReadOnlyList<RequisitionLineDto> Lines,
    IReadOnlyList<SnapshotDto> Snapshots, IReadOnlyList<ApprovalDto> Approvals, IReadOnlyList<LinkedDocument> Documents,
    bool CanEdit, bool CanSubmit, bool CanCancel, bool CanSource, byte[] RowVersion);

public sealed record SaveRequisitionLine(string? Description, string? Specification, decimal Quantity, Guid UnitId, decimal UnitPrice, decimal TaxRate);

public sealed record SaveRequisitionRequest(
    string? Title, Guid DepartmentId, Guid CostCentreId, Guid CategoryId, DateOnly RequiredDate, string? Justification,
    IReadOnlyList<SaveRequisitionLine>? Lines, byte[]? RowVersion);

public sealed class RequisitionService(UseCase uc, ApprovalWorkflow workflow, ApprovalService approvals, BudgetService budgets, HistoryService history)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<RequisitionListItem>> ListAsync(ListQuery list, bool mine, Guid? categoryId, bool sourceable, CancellationToken ct)
    {
        var query = Db.Requisitions.AsNoTracking().VisibleTo(uc.User);
        var me = uc.User.UserId;
        if (mine) query = query.Where(r => r.RequesterId == me);
        if (list.Statuses<RequisitionStatus>() is { Length: > 0 } statuses) query = query.Where(r => statuses.Contains(r.Status));
        if (list.DepartmentId is { } department) query = query.Where(r => r.DepartmentId == department);
        if (categoryId is not null) query = query.Where(r => r.CategoryId == categoryId);
        if (list.From is { } from) query = query.Where(r => r.CreatedAt >= from.StartOfDayUtc());
        if (list.To is { } to) query = query.Where(r => r.CreatedAt < to.AddDays(1).StartOfDayUtc());
        if (sourceable)
            query = query.Where(r => r.Status == RequisitionStatus.Approved && r.ReservedAmount > 0
                && !Db.Rfqs.Any(q => q.RequisitionId == r.Id && q.Status != RfqStatus.Cancelled));
        if (list.Term is { } term) query = query.Where(r => r.Reference.Contains(term) || r.Title.Contains(term));
        return await query.SortBy(list.Sort, "-createdAt", new()
        {
            ["createdAt"] = r => r.CreatedAt,
            ["reference"] = r => r.Reference,
            ["title"] = r => r.Title,
            ["department"] = r => r.Department!.Name,
            ["total"] = r => r.Total,
            ["status"] = r => r.Status,
            ["requiredDate"] = r => r.RequiredDate
        }).Select(r => new RequisitionListItem(r.Id, r.Reference, r.Title, r.Department!.Name, r.Category!.Name,
            Db.Users.Where(u => u.Id == r.RequesterId).Select(u => u.DisplayName).First(), r.Total, r.Status, r.RequiredDate,
            r.CreatedAt, r.SubmittedAt)).ToPageAsync(list, ct);
    }

    public async Task<RequisitionDto> GetAsync(Guid id, CancellationToken ct)
    {
        var r = await Db.Requisitions.AsNoTracking().VisibleTo(uc.User)
            .Include(x => x.Department).Include(x => x.CostCentre).Include(x => x.Category)
            .Include(x => x.Lines).ThenInclude(l => l.Unit).Include(x => x.Snapshots)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw Fail.NotFound("Requisition");
        var names = await Db.NamesAsync([r.RequesterId], ct);
        var rfqs = await Db.Rfqs.AsNoTracking().Where(q => q.RequisitionId == id)
            .Select(q => new { q.Id, q.Reference, q.Status, q.CreatedAt }).ToListAsync(ct);
        var orders = await Db.PurchaseOrders.AsNoTracking().Where(o => o.RequisitionId == id)
            .Select(o => new { o.Id, o.Reference, o.Status, o.CreatedAt, Total = o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo).Select(v => v.Total).First() })
            .ToListAsync(ct);
        var documents = rfqs.Select(q => new LinkedDocument("Rfq", q.Id, q.Reference, q.Status.ToString(), null, q.CreatedAt))
            .Concat(orders.Select(o => new LinkedDocument("PurchaseOrder", o.Id, o.Reference, o.Status.ToString(), o.Total, o.CreatedAt)))
            .OrderBy(d => d.At).ToList();
        var own = r.RequesterId == uc.User.UserId;
        var activeSourcing = rfqs.Any(q => q.Status != RfqStatus.Cancelled);
        return new RequisitionDto(r.Id, r.Reference, r.Title, r.DepartmentId, r.Department!.Name, r.CostCentreId, r.CostCentre!.Name,
            r.CategoryId, r.Category!.Name, r.RequesterId, names.Of(r.RequesterId), r.RequiredDate, r.Justification, r.Status, r.StatusReason,
            r.Subtotal, r.TaxTotal, r.Total, r.ReservedAmount, r.RevisionNo, r.CreatedAt, r.SubmittedAt, r.ApprovedAt,
            [.. r.Lines.OrderBy(l => l.LineNo).Select(l => new RequisitionLineDto(l.Id, l.LineNo, l.Description, l.Specification, l.Quantity,
                l.UnitId, l.Unit!.Code, l.UnitPrice, l.TaxRate, l.NetAmount, l.TaxAmount))],
            [.. r.Snapshots.OrderByDescending(s => s.RevisionNo).Select(s => new SnapshotDto(s.RevisionNo, s.Total, s.SubmittedAt))],
            await approvals.ForDocumentAsync(id, ct), documents,
            own && r.IsEditable, own && r.IsEditable && r.Lines.Count > 0, CancelDenial(r, activeSourcing) is null,
            uc.User.Can(Permissions.RfqsManage) && r.Status == RequisitionStatus.Approved && r.ReservedAmount > 0 && !activeSourcing, r.RowVersion);
    }

    public Task<RequisitionDto> CreateAsync(SaveRequisitionRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await CheckReferencesAsync(request, ct);
        var requisition = new Requisition(await Db.NextReferenceAsync("REQ", ct), uc.User.UserId, Header(request), Lines(request), uc.Now);
        Db.Requisitions.Add(requisition);
        await uc.CommitStepAsync("requisition.created", requisition, requisition.Reference, ct);
        return await GetAsync(requisition.Id, ct);
    }, ct);

    public Task<RequisitionDto> UpdateAsync(Guid id, SaveRequisitionRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var requisition = await LoadOwnAsync(id, ct);
        UseCase.Expect(requisition, request.RowVersion);
        await CheckReferencesAsync(request, ct);
        requisition.Update(Header(request), Lines(request), uc.Now);
        await uc.CommitStepAsync("requisition.updated", requisition, requisition.Reference, ct);
        return await GetAsync(id, ct);
    }, ct);

    public Task<RequisitionDto> SubmitAsync(Guid id, VersionedRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("requisition.submit", new { id, request }, async () =>
        {
            var requisition = await LoadOwnAsync(id, ct);
            UseCase.Expect(requisition, request.RowVersion);
            if (requisition.RequiredDate < uc.Today) throw Fail.Validation("requiredDate", "The required date has already passed.");
            var today = uc.Today;
            var year = await Db.FiscalYears.FirstOrDefaultAsync(f => f.IsOpen && f.StartDate <= today && f.EndDate >= today, ct)
                ?? throw Fail.Rule("budget.no_fiscal_year", "No fiscal year is open for today's date.");
            var allocationId = await Db.BudgetAllocations.Where(b => b.FiscalYear == year.Year && b.DepartmentId == requisition.DepartmentId
                    && b.CategoryId == requisition.CategoryId).Select(b => (Guid?)b.Id).FirstOrDefaultAsync(ct)
                ?? throw Fail.Rule("budget.missing", $"There is no {year.Year} budget for this department and category.");
            requisition.Submit(allocationId, Snapshot(requisition), uc.Now);
            await workflow.StartAsync(new ApprovalSubject(ApprovalDocumentType.Requisition, id, requisition.Reference, requisition.Title,
                requisition.Total, requisition.DepartmentId, requisition.RequesterId, Link(id)), ct);
            await uc.CommitStepAsync("requisition.submitted", requisition, requisition.Reference, ct);
            return await GetAsync(id, ct);
        }, ct);

    public Task<RequisitionDto> CancelAsync(Guid id, ReasonRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await Db.LockAsync<Requisition>(id, ct);
        var requisition = await Db.Requisitions.VisibleTo(uc.User).FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw Fail.NotFound("Requisition");
        UseCase.Expect(requisition, request.RowVersion);
        new Validator().Text(request.Reason, "reason", "Reason", 1000, min: 5).ThrowIfInvalid();
        var activeSourcing = await Db.Rfqs.AnyAsync(q => q.RequisitionId == id && q.Status != RfqStatus.Cancelled, ct);
        if (CancelDenial(requisition, activeSourcing) is { } denial) throw denial;

        var release = requisition.ReservedAmount;
        requisition.Cancel(request.Reason!.Trim(), uc.Now);
        await workflow.CancelOpenAsync(id, ct);
        if (release > 0)
        {
            var budget = await budgets.LoadLockedAsync(requisition.BudgetAllocationId!.Value, ct);
            budget.ReleaseReservation(release, budgets.Source("Requisition", id, requisition.Reference, request.Reason));
        }
        if (requisition.RequesterId != uc.User.UserId)
            uc.Notify.Users([requisition.RequesterId], "Request cancelled", $"{requisition.Reference} was cancelled: {request.Reason}", Link(id));
        await uc.CommitStepAsync("requisition.cancelled", requisition, requisition.Reference, ct, request.Reason);
        return await GetAsync(id, ct);
    }, ct);

    public async Task<IReadOnlyList<HistoryItem>> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (!await Db.Requisitions.VisibleTo(uc.User).AnyAsync(r => r.Id == id, ct)) throw Fail.NotFound("Requisition");
        return await history.ForAsync(id, ct);
    }

    public static string Link(Guid id) => $"/requisitions/{id}";

    /// <summary>
    /// Requesters may withdraw until approval. After that a reservation exists, so releasing it
    /// needs a finance or procurement officer.
    /// </summary>
    private AppException? CancelDenial(Requisition r, bool activeSourcing)
    {
        if (r.Status is RequisitionStatus.Cancelled or RequisitionStatus.Rejected) return Fail.Transition("requisition", r.Status, "cancel");
        if (r.Status == RequisitionStatus.Approved)
        {
            if (!uc.User.Is(Roles.FinanceOfficer) && !uc.User.Is(Roles.ProcurementOfficer))
                return Fail.Forbidden("An approved request holds budget. Ask finance or procurement to cancel it.");
            if (activeSourcing) return Fail.Conflict("requisition.in_sourcing", "Cancel the RFQ or order for this request first.");
            return null;
        }
        return r.RequesterId == uc.User.UserId ? null : Fail.Forbidden("Only the requester can withdraw this request.");
    }

    private async Task<Requisition> LoadOwnAsync(Guid id, CancellationToken ct)
    {
        await Db.LockAsync<Requisition>(id, ct);
        var requisition = await Db.Requisitions.VisibleTo(uc.User).Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw Fail.NotFound("Requisition");
        if (requisition.RequesterId != uc.User.UserId) throw Fail.Forbidden("Only the requester can change this request.");
        return requisition;
    }

    private async Task CheckReferencesAsync(SaveRequisitionRequest request, CancellationToken ct)
    {
        var own = uc.User.DepartmentId;
        var allowed = request.DepartmentId == own || uc.User.ManagedDepartmentIds.Contains(request.DepartmentId);
        var units = (request.Lines ?? []).Select(l => l.UnitId).Distinct().ToList();
        var check = new Validator()
            .Check(allowed, "departmentId", "You can only raise requests for your own department.")
            .Check(await Db.Departments.AnyAsync(d => d.Id == request.DepartmentId && d.IsActive, ct), "departmentId", "Choose an active department.")
            .Check(await Db.CostCentres.AnyAsync(c => c.Id == request.CostCentreId && c.DepartmentId == request.DepartmentId && c.IsActive, ct),
                "costCentreId", "Choose a cost centre in this department.")
            .Check(await Db.Categories.AnyAsync(c => c.Id == request.CategoryId && c.IsActive, ct), "categoryId", "Choose a category.")
            .Check(request.RequiredDate != default, "requiredDate", "Set the date you need this by.")
            .Check(await Db.Units.CountAsync(u => units.Contains(u.Id) && u.IsActive, ct) == units.Count, "lines", "Choose a unit for every line.");
        check.ThrowIfInvalid();
    }

    private static RequisitionHeader Header(SaveRequisitionRequest r) =>
        new(r.Title ?? "", r.DepartmentId, r.CostCentreId, r.CategoryId, r.RequiredDate, r.Justification ?? "");

    private static List<RequisitionLineInput> Lines(SaveRequisitionRequest r) =>
        [.. (r.Lines ?? []).Select(l => new RequisitionLineInput(l.Description ?? "", l.Specification, l.Quantity, l.UnitId, l.UnitPrice, l.TaxRate))];

    private static string Snapshot(Requisition r) => JsonSerializer.Serialize(new
    {
        r.Reference,
        r.Title,
        r.DepartmentId,
        r.CostCentreId,
        r.CategoryId,
        r.RequiredDate,
        r.Justification,
        r.Subtotal,
        r.TaxTotal,
        r.Total,
        Lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.Description, l.Specification, l.Quantity, l.UnitId, l.UnitPrice, l.TaxRate, l.NetAmount, l.TaxAmount })
    });
}

public sealed class RequisitionApprovalHandler(UseCase uc, BudgetService budgets) : IApprovalHandler
{
    public bool Handles(ApprovalDocumentType type) => type == ApprovalDocumentType.Requisition;
    public string LinkFor(ApprovalInstance approval) => RequisitionService.Link(approval.DocumentId);

    public async Task OnDecidedAsync(ApprovalInstance approval, ApprovalDecisionKind kind, string? reason, CancellationToken ct)
    {
        await uc.Db.LockAsync<Requisition>(approval.DocumentId, ct);
        var requisition = await uc.Db.Requisitions.FirstAsync(r => r.Id == approval.DocumentId, ct);
        var link = LinkFor(approval);
        switch (approval.Status)
        {
            case ApprovalStatus.Pending:
                if (requisition.Status != RequisitionStatus.PendingManager) return;
                requisition.ForwardToFinance(uc.Now);
                await uc.CommitStepAsync("requisition.manager_approved", requisition, requisition.Reference, ct, reason);
                uc.Notify.Users([requisition.RequesterId], "Request approved by department",
                    $"{requisition.Reference} moved to budget review.", link);
                break;
            case ApprovalStatus.Approved:
                var budget = await budgets.LoadLockedAsync(requisition.BudgetAllocationId!.Value, ct);
                budget.Reserve(requisition.Total, budgets.Source("Requisition", requisition.Id, requisition.Reference));
                requisition.Approve(uc.Now);
                await uc.CommitStepAsync("requisition.approved", requisition, requisition.Reference, ct, reason);
                uc.Notify.Users([requisition.RequesterId], "Request approved",
                    $"{requisition.Reference} is approved and {Money.Format(requisition.Total)} is reserved.", link);
                uc.Notify.Role(Roles.ProcurementOfficer, "Request ready to source",
                    $"{requisition.Reference} \"{requisition.Title}\" is approved.", link);
                break;
            case ApprovalStatus.Rejected:
                requisition.Reject(reason!, uc.Now);
                await uc.CommitStepAsync("requisition.rejected", requisition, requisition.Reference, ct, reason);
                uc.Notify.Users([requisition.RequesterId], "Request rejected", $"{requisition.Reference}: {reason}", link);
                break;
            case ApprovalStatus.Returned:
                requisition.Return(reason!, uc.Now);
                await uc.CommitStepAsync("requisition.returned", requisition, requisition.Reference, ct, reason);
                uc.Notify.Users([requisition.RequesterId], "Request needs changes", $"{requisition.Reference}: {reason}", link);
                break;
        }
    }
}
