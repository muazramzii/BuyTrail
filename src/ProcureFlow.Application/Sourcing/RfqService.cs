using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Security;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Sourcing;

public sealed record RfqListItem(
    Guid Id, string Reference, string Title, string DepartmentName, string CategoryName, RfqStatus Status, DateTimeOffset? Deadline,
    int InvitedCount, int QuotedCount, DateTimeOffset CreatedAt);

public sealed record RfqLineDto(Guid Id, int LineNo, string Description, string? Specification, decimal Quantity, string UnitCode);
public sealed record InvitationDto(Guid SupplierId, string SupplierName, InvitationStatus Status, DateTimeOffset? InvitedAt, DateTimeOffset? RespondedAt);
public sealed record AwardDto(
    Guid Id, Guid QuotationId, Guid SupplierId, string SupplierName, decimal Amount, string Reason, AwardStatus Status, string? StatusReason,
    string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt, IReadOnlyList<ApprovalDto> Approvals);

public sealed record RfqDto(
    Guid Id, string Reference, Guid RequisitionId, string RequisitionReference, string Title, string DepartmentName, Guid CategoryId,
    string CategoryName, string Terms, DateTimeOffset? Deadline, RfqStatus Status, string? StatusReason, ScoringWeights Weights,
    string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt, DateTimeOffset? ClosedAt, decimal EstimatedTotal,
    IReadOnlyList<RfqLineDto> Lines, IReadOnlyList<InvitationDto> Invitations, IReadOnlyList<AwardDto> Awards,
    LinkedOrder? Order, bool CanManage, byte[] RowVersion);

public sealed record LinkedOrder(Guid Id, string Reference, string Status);

public sealed record ScoreDto(decimal Price, decimal Delivery, decimal Warranty, decimal PaymentTerms, decimal Weighted, int Rank);
public sealed record QuoteLineDto(Guid RfqLineId, int LineNo, decimal Quantity, decimal UnitPrice, decimal TaxRate, decimal NetAmount, decimal TaxAmount);

public sealed record QuoteColumn(
    Guid QuotationId, string Reference, Guid SupplierId, string SupplierName, int VersionNo, decimal Subtotal, decimal TaxTotal,
    decimal ShippingAmount, decimal Total, int DeliveryDays, int WarrantyMonths, int PaymentTermDays, DateOnly ValidUntil, bool IsExpired,
    string? Terms, DateTimeOffset SubmittedAt, IReadOnlyList<QuoteLineDto> Lines, ScoreDto? Score);

public sealed record RfqComparison(Guid RfqId, RfqStatus Status, ScoringWeights Weights, IReadOnlyList<RfqLineDto> Lines, IReadOnlyList<QuoteColumn> Quotes);

public sealed record CreateRfqRequest(Guid RequisitionId);
public sealed record UpdateRfqRequest(string? Title, string? Terms, DateTimeOffset? Deadline, ScoringWeights? Weights, IReadOnlyList<Guid>? SupplierIds, byte[]? RowVersion);
public sealed record EvaluateRequest(ScoringWeights? Weights, byte[]? RowVersion);
public sealed record AwardRequest(Guid QuotationId, string? Reason, byte[]? RowVersion);

public sealed class RfqService(UseCase uc, ApprovalWorkflow workflow, ApprovalService approvals, HistoryService history)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<RfqListItem>> ListAsync(ListQuery list, CancellationToken ct)
    {
        var query = Db.Rfqs.AsNoTracking().VisibleTo(uc.User);
        if (list.Statuses<RfqStatus>() is { Length: > 0 } statuses) query = query.Where(r => statuses.Contains(r.Status));
        if (list.DepartmentId is { } department) query = query.Where(r => r.DepartmentId == department);
        if (list.Term is { } term) query = query.Where(r => r.Reference.Contains(term) || r.Title.Contains(term));
        return await query.SortBy(list.Sort, "-createdAt", new()
        {
            ["createdAt"] = r => r.CreatedAt,
            ["reference"] = r => r.Reference,
            ["title"] = r => r.Title,
            ["deadline"] = r => r.Deadline,
            ["status"] = r => r.Status
        }).Select(r => new RfqListItem(r.Id, r.Reference, r.Title, r.Department!.Name, r.Category!.Name, r.Status, r.Deadline,
            r.Invitations.Count, r.Invitations.Count(i => i.Status == InvitationStatus.Quoted), r.CreatedAt)).ToPageAsync(list, ct);
    }

    public async Task<RfqDto> GetAsync(Guid id, CancellationToken ct)
    {
        var r = await Db.Rfqs.AsNoTracking().VisibleTo(uc.User).Include(x => x.Requisition).Include(x => x.Department).Include(x => x.Category)
            .Include(x => x.Lines).ThenInclude(l => l.Unit).Include(x => x.Invitations).ThenInclude(i => i.Supplier)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw Fail.NotFound("RFQ");
        var awards = await Db.Awards.AsNoTracking().Include(a => a.Supplier).Where(a => a.RfqId == id).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        var names = await Db.NamesAsync([r.CreatedById, .. awards.Select(a => (Guid?)a.CreatedById)], ct);
        var awardDtos = new List<AwardDto>();
        foreach (var a in awards)
            awardDtos.Add(new AwardDto(a.Id, a.QuotationId, a.SupplierId, a.Supplier!.Name, a.Amount, a.Reason, a.Status, a.StatusReason,
                names.Of(a.CreatedById), a.CreatedAt, a.DecidedAt, await approvals.ForDocumentAsync(a.Id, ct)));
        var order = await Db.PurchaseOrders.Where(o => o.RfqId == id).OrderByDescending(o => o.CreatedAt)
            .Select(o => new LinkedOrder(o.Id, o.Reference, o.Status.ToString())).FirstOrDefaultAsync(ct);
        return new RfqDto(r.Id, r.Reference, r.RequisitionId, r.Requisition!.Reference, r.Title, r.Department!.Name, r.CategoryId, r.Category!.Name,
            r.Terms, r.Deadline, r.Status, r.StatusReason, r.Weights, names.Of(r.CreatedById), r.CreatedAt, r.PublishedAt, r.ClosedAt,
            r.Requisition.Total, LineDtos(r), [.. r.Invitations.OrderBy(i => i.Supplier!.Name)
                .Select(i => new InvitationDto(i.SupplierId, i.Supplier!.Name, i.Status, i.InvitedAt, i.RespondedAt))],
            awardDtos, order, uc.User.Can(Permissions.RfqsManage), r.RowVersion);
    }

    public Task<RfqDto> CreateAsync(CreateRfqRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await Db.LockAsync<Requisition>(request.RequisitionId, ct);
        var requisition = await Db.Requisitions.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == request.RequisitionId, ct)
            ?? throw Fail.NotFound("Requisition");
        if (await Db.Rfqs.AnyAsync(r => r.RequisitionId == requisition.Id && r.Status != RfqStatus.Cancelled, ct))
            throw Fail.Conflict("rfq.exists", "This request already has an active RFQ.");
        var rfq = new Rfq(await Db.NextReferenceAsync("RFQ", ct), requisition, uc.User.UserId, uc.Now);
        Db.Rfqs.Add(rfq);
        await uc.CommitStepAsync("rfq.created", rfq, rfq.Reference, ct);
        return await GetAsync(rfq.Id, ct);
    }, ct);

    public Task<RfqDto> UpdateAsync(Guid id, UpdateRfqRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async rfq =>
    {
        var ids = (request.SupplierIds ?? []).Distinct().ToList();
        var suppliers = await Db.Suppliers.Include(s => s.Categories).Where(s => ids.Contains(s.Id)).ToListAsync(ct);
        if (suppliers.Count != ids.Count) throw Fail.Validation("supplierIds", "One of the selected suppliers does not exist.");
        rfq.Update(request.Title ?? "", request.Terms ?? "", request.Deadline, request.Weights ?? ScoringWeights.Default, suppliers, uc.Now);
        await uc.CommitStepAsync("rfq.updated", rfq, rfq.Reference, ct);
    }, ct);

    public Task<RfqDto> PublishAsync(Guid id, VersionedRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async rfq =>
    {
        rfq.Publish(uc.Now);
        foreach (var invitation in rfq.Invitations)
            uc.Notify.Supplier(invitation.SupplierId, "New quotation request", $"{rfq.Reference} \"{rfq.Title}\" is open for quotations.", PortalLink(id));
        await uc.CommitStepAsync("rfq.published", rfq, rfq.Reference, ct);
    }, ct);

    public Task<RfqDto> CloseAsync(Guid id, ReasonRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async rfq =>
    {
        rfq.Close(request.Reason, uc.Now);
        await uc.CommitStepAsync("rfq.closed", rfq, rfq.Reference, ct, request.Reason);
    }, ct);

    public Task<RfqDto> CancelAsync(Guid id, ReasonRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async rfq =>
    {
        new Validator().Text(request.Reason, "reason", "Reason", 1000, min: 5).ThrowIfInvalid();
        if (await Db.Awards.AnyAsync(a => a.RfqId == id && a.Status == AwardStatus.PendingApproval, ct))
            throw Fail.Conflict("rfq.award_pending", "An award is waiting for approval. Have it rejected before cancelling the RFQ.");
        var wasOpen = rfq.Status is RfqStatus.Open or RfqStatus.Closed or RfqStatus.Evaluated;
        rfq.Cancel(request.Reason!, uc.Now);
        if (wasOpen)
            foreach (var invitation in rfq.Invitations.Where(i => i.Status != InvitationStatus.Declined))
                uc.Notify.Supplier(invitation.SupplierId, "Quotation request cancelled", $"{rfq.Reference} was cancelled.", PortalLink(id));
        await uc.CommitStepAsync("rfq.cancelled", rfq, rfq.Reference, ct, request.Reason);
    }, ct);

    public async Task<RfqComparison> CompareAsync(Guid id, CancellationToken ct)
    {
        var rfq = await Db.Rfqs.AsNoTracking().VisibleTo(uc.User).Include(r => r.Lines).ThenInclude(l => l.Unit).Include(r => r.Scores)
            .FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw Fail.NotFound("RFQ");
        // Prices stay sealed until quoting ends, even for procurement.
        if (rfq.Status is RfqStatus.Draft or RfqStatus.Open)
            throw Fail.Conflict("rfq.sealed", "Quotations stay sealed until the RFQ closes.");
        var quotes = await Db.Quotations.AsNoTracking().Where(q => q.RfqId == id).Include(q => q.Supplier)
            .Include(q => q.Versions).ThenInclude(v => v.Lines).ToListAsync(ct);
        var today = uc.Today;
        var columns = quotes.Where(q => q.CurrentVersion is not null).Select(q =>
        {
            var v = q.CurrentVersion!;
            var s = rfq.Scores.FirstOrDefault(x => x.QuotationId == q.Id);
            return new QuoteColumn(q.Id, q.Reference, q.SupplierId, q.Supplier!.Name, v.VersionNo, v.Subtotal, v.TaxTotal, v.ShippingAmount, v.Total,
                v.DeliveryDays, v.WarrantyMonths, v.PaymentTermDays, v.ValidUntil, v.ValidUntil < today, v.Terms, v.SubmittedAt,
                [.. v.Lines.OrderBy(l => l.LineNo).Select(l => new QuoteLineDto(l.RfqLineId, l.LineNo, l.Quantity, l.UnitPrice, l.TaxRate, l.NetAmount, l.TaxAmount))],
                s is null ? null : new ScoreDto(s.PriceScore, s.DeliveryScore, s.WarrantyScore, s.PaymentTermsScore, s.WeightedScore, s.Rank));
        }).OrderBy(c => c.Score?.Rank ?? int.MaxValue).ThenBy(c => c.Total).ToList();
        return new RfqComparison(id, rfq.Status, rfq.Weights, LineDtos(rfq), columns);
    }

    public Task<RfqComparison> EvaluateAsync(Guid id, EvaluateRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var rfq = await LoadLockedAsync(id, request.RowVersion, ct);
        if (await Db.Awards.AnyAsync(a => a.RfqId == id && a.Status == AwardStatus.PendingApproval, ct))
            throw Fail.Conflict("rfq.award_pending", "An award is already waiting for approval.");
        var quotes = await Db.Quotations.AsNoTracking().Where(q => q.RfqId == id).Include(q => q.Versions).ToListAsync(ct);
        await Db.Entry(rfq).Collection(nameof(Rfq.Scores)).LoadAsync(ct);
        rfq.Evaluate([.. quotes.Select(q => q.CurrentVersion).OfType<QuotationVersion>()], request.Weights ?? rfq.Weights, uc.Now);
        await uc.CommitStepAsync("rfq.evaluated", rfq, rfq.Reference, ct);
        return await CompareAsync(id, ct);
    }, ct);

    public Task<RfqDto> AwardAsync(Guid id, AwardRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("rfq.award", new { id, request }, async () =>
        {
            var rfq = await LoadLockedAsync(id, request.RowVersion, ct);
            if (await Db.Awards.AnyAsync(a => a.RfqId == id && a.Status == AwardStatus.PendingApproval, ct))
                throw Fail.Conflict("rfq.award_pending", "An award is already waiting for approval.");
            var quotation = await Db.Quotations.Include(q => q.Versions).Include(q => q.Supplier)
                .FirstOrDefaultAsync(q => q.Id == request.QuotationId && q.RfqId == id, ct) ?? throw Fail.NotFound("Quotation");
            var version = quotation.CurrentVersion!;
            if (version.ValidUntil < uc.Today) throw Fail.Rule("quotation.expired", "This quotation is no longer valid.");
            if (quotation.Supplier!.Status != SupplierStatus.Active) throw Fail.Rule("supplier.suspended", "This supplier is suspended.");
            var award = new Award(rfq, quotation, version, request.Reason ?? "", uc.User.UserId, uc.Now);
            Db.Awards.Add(award);
            var requesterId = await Db.Requisitions.Where(r => r.Id == rfq.RequisitionId).Select(r => r.RequesterId).FirstAsync(ct);
            await workflow.StartAsync(new ApprovalSubject(ApprovalDocumentType.Award, award.Id, rfq.Reference,
                $"{rfq.Title} to {quotation.Supplier.Name}", award.Amount, rfq.DepartmentId, requesterId, Link(id)), ct);
            uc.Audit.Event("rfq.award_proposed", nameof(Rfq), id, rfq.Reference, request.Reason);
            await uc.CommitStepAsync("award.proposed", award, rfq.Reference, ct, request.Reason);
            return await GetAsync(id, ct);
        }, ct);

    /// <summary>Closes RFQs whose deadline has passed. Run by the scheduler.</summary>
    public async Task<int> CloseExpiredAsync(CancellationToken ct)
    {
        var now = uc.Now;
        var ids = await Db.Rfqs.Where(r => r.Status == RfqStatus.Open && r.Deadline < now).Select(r => r.Id).ToListAsync(ct);
        foreach (var id in ids)
        {
            await uc.RunAsync(async () =>
            {
                await Db.LockAsync<Rfq>(id, ct);
                var rfq = await Db.Rfqs.Include(r => r.Invitations).FirstAsync(r => r.Id == id, ct);
                if (rfq.Status != RfqStatus.Open) return 0;
                rfq.Close(null, now);
                uc.Notify.Users([rfq.CreatedById], "RFQ closed", $"{rfq.Reference} reached its deadline and is ready to evaluate.", Link(id));
                await uc.CommitStepAsync("rfq.closed", rfq, rfq.Reference, ct, "Deadline reached");
                return 1;
            }, ct);
        }
        return ids.Count;
    }

    public async Task<IReadOnlyList<HistoryItem>> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (!await Db.Rfqs.VisibleTo(uc.User).AnyAsync(r => r.Id == id, ct)) throw Fail.NotFound("RFQ");
        return await history.ForAsync(id, ct);
    }

    public static string Link(Guid id) => $"/rfqs/{id}";
    public static string PortalLink(Guid id) => $"/portal/invitations/{id}";

    internal static List<RfqLineDto> LineDtos(Rfq r) =>
        [.. r.Lines.OrderBy(l => l.LineNo).Select(l => new RfqLineDto(l.Id, l.LineNo, l.Description, l.Specification, l.Quantity, l.Unit!.Code))];

    private Task<RfqDto> ChangeAsync(Guid id, byte[]? rowVersion, Func<Rfq, Task> change, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await change(await LoadLockedAsync(id, rowVersion, ct));
        return await GetAsync(id, ct);
    }, ct);

    private async Task<Rfq> LoadLockedAsync(Guid id, byte[]? rowVersion, CancellationToken ct)
    {
        await Db.LockAsync<Rfq>(id, ct);
        var rfq = await Db.Rfqs.Include(r => r.Lines).Include(r => r.Invitations).FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw Fail.NotFound("RFQ");
        UseCase.Expect(rfq, rowVersion);
        return rfq;
    }
}

public sealed class AwardApprovalHandler(UseCase uc) : IApprovalHandler
{
    public bool Handles(ApprovalDocumentType type) => type == ApprovalDocumentType.Award;

    public string LinkFor(ApprovalInstance approval) =>
        RfqService.Link(uc.Db.Awards.Where(a => a.Id == approval.DocumentId).Select(a => a.RfqId).First());

    public async Task OnDecidedAsync(ApprovalInstance approval, ApprovalDecisionKind kind, string? reason, CancellationToken ct)
    {
        if (approval.Status == ApprovalStatus.Pending) return;
        var award = await uc.Db.Awards.Include(a => a.Supplier).FirstAsync(a => a.Id == approval.DocumentId, ct);
        await uc.Db.LockAsync<Rfq>(award.RfqId, ct);
        var rfq = await uc.Db.Rfqs.Include(r => r.Invitations).FirstAsync(r => r.Id == award.RfqId, ct);
        var link = RfqService.Link(rfq.Id);
        if (approval.Status == ApprovalStatus.Approved)
        {
            award.Approve(uc.Now);
            rfq.MarkAwarded(uc.Now);
            uc.Notify.Users([award.CreatedById], "Award approved", $"{rfq.Reference} is awarded to {award.Supplier!.Name}. Create the purchase order next.", link);
            foreach (var invitation in rfq.Invitations.Where(i => i.Status == InvitationStatus.Quoted))
                uc.Notify.Supplier(invitation.SupplierId, invitation.SupplierId == award.SupplierId ? "Your quotation was selected" : "Quotation outcome",
                    invitation.SupplierId == award.SupplierId ? $"{rfq.Reference}: a purchase order will follow." : $"{rfq.Reference} was awarded to another supplier.",
                    RfqService.PortalLink(rfq.Id));
            await uc.CommitStepAsync("rfq.awarded", rfq, rfq.Reference, ct, reason);
            return;
        }
        award.Reject(reason!, uc.Now);
        uc.Notify.Users([award.CreatedById], "Award not approved", $"{rfq.Reference}: {reason}", link);
        uc.Audit.Event("rfq.award_rejected", nameof(Rfq), rfq.Id, rfq.Reference, reason);
        await uc.CommitStepAsync("award.rejected", award, rfq.Reference, ct, reason);
    }
}
