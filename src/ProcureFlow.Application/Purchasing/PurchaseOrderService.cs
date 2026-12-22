using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Budgets;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Security;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Purchasing;

public sealed record OrderListItem(
    Guid Id, string Reference, string Title, string SupplierName, string DepartmentName, PurchaseOrderStatus Status, decimal Total,
    DateOnly ExpectedDeliveryDate, DateTimeOffset CreatedAt, DateTimeOffset? IssuedAt, decimal OrderedQuantity, decimal AcceptedQuantity);

public sealed record OrderLineDto(
    int LineNo, string Description, string? Specification, string UnitCode, decimal Quantity, decimal UnitPrice, decimal TaxRate,
    decimal NetAmount, decimal TaxAmount, decimal Accepted, decimal Rejected, decimal Invoiced);

public sealed record OrderVersionDto(
    int VersionNo, PurchaseOrderVersionStatus Status, string? ChangeReason, string SupplierName, string SupplierRegistrationNo,
    string SupplierContact, string SupplierEmail, string SupplierPhone, string SupplierAddress, string DeliveryAddress,
    DateOnly ExpectedDeliveryDate, string Terms, int PaymentTermDays, int WarrantyMonths, decimal Subtotal, decimal TaxTotal,
    decimal ShippingAmount, decimal Total, DateTimeOffset CreatedAt, DateTimeOffset? ApprovedAt, DateTimeOffset? IssuedAt, IReadOnlyList<OrderLineDto> Lines);

public sealed record OrderActions(
    bool Edit, bool Submit, bool Issue, bool Amend, bool IssueAmendment, bool Cancel, bool Close, bool ShortClose,
    bool Acknowledge, bool Decline, bool Receive, bool Invoice);

public sealed record OrderDto(
    Guid Id, string Reference, string Title, PurchaseOrderStatus Status, string? StatusReason, Guid SupplierId, string DepartmentName,
    Guid? RequisitionId, string? RequisitionReference, Guid? RfqId, string? RfqReference, string CreatedBy, DateTimeOffset CreatedAt,
    DateTimeOffset? IssuedAt, DateTimeOffset? AcknowledgedAt, DateTimeOffset? ClosedAt, bool IsShortClosed, decimal? OutstandingCommitment,
    decimal PaidAmount, OrderVersionDto Current, OrderVersionDto? PendingAmendment, IReadOnlyList<OrderVersionDto> Versions,
    IReadOnlyList<LinkedReceipt> Receipts, IReadOnlyList<LinkedInvoice> Invoices, IReadOnlyList<ApprovalDto> Approvals,
    OrderActions Actions, byte[] RowVersion);

public sealed record LinkedReceipt(Guid Id, string Reference, string Status, DateOnly ReceivedDate, decimal Accepted, decimal Rejected);
public sealed record LinkedInvoice(Guid Id, string Reference, string SupplierInvoiceNo, string Status, decimal Total, decimal PaidAmount);

public sealed record CreateOrderRequest(Guid RfqId, string? DeliveryAddress, DateOnly? ExpectedDeliveryDate, string? Terms);
public sealed record UpdateOrderRequest(string? DeliveryAddress, DateOnly ExpectedDeliveryDate, string? Terms, byte[]? RowVersion);
public sealed record AmendLine(int LineNo, decimal Quantity, decimal UnitPrice);
public sealed record AmendOrderRequest(
    string? Reason, string? DeliveryAddress, DateOnly ExpectedDeliveryDate, string? Terms, decimal ShippingAmount, IReadOnlyList<AmendLine>? Lines, byte[]? RowVersion);
public sealed record CloseOrderRequest(bool ShortClose, string? Reason, byte[]? RowVersion);
public sealed record CancelOrderRequest(string? Reason, bool ReopenSourcing, byte[]? RowVersion);

public sealed class PurchaseOrderService(UseCase uc, ApprovalWorkflow workflow, ApprovalService approvals, BudgetService budgets, HistoryService history)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<OrderListItem>> ListAsync(ListQuery list, Guid? supplierId, CancellationToken ct)
    {
        var query = Db.PurchaseOrders.AsNoTracking().VisibleTo(uc.User);
        if (list.Statuses<PurchaseOrderStatus>() is { Length: > 0 } statuses) query = query.Where(o => statuses.Contains(o.Status));
        if (list.DepartmentId is { } department) query = query.Where(o => o.DepartmentId == department);
        if (supplierId is not null) query = query.Where(o => o.SupplierId == supplierId);
        if (list.Term is { } term) query = query.Where(o => o.Reference.Contains(term) || o.Title.Contains(term) || o.Supplier!.Name.Contains(term));
        return await query.SortBy(list.Sort, "-createdAt", new()
        {
            ["createdAt"] = o => o.CreatedAt,
            ["reference"] = o => o.Reference,
            ["title"] = o => o.Title,
            ["supplier"] = o => o.Supplier!.Name,
            ["status"] = o => o.Status,
            ["total"] = o => o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo).Select(v => v.Total).First()
        }).Select(o => new
        {
            Order = o,
            Supplier = o.Supplier!.Name,
            Department = o.Department!.Name,
            Version = o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo).Select(v => new { v.Total, v.ExpectedDeliveryDate, Quantity = v.Lines.Sum(l => l.Quantity) }).First(),
            Accepted = Db.GoodsReceipts.Where(g => g.PurchaseOrderId == o.Id && g.Status == Domain.Receiving.GoodsReceiptStatus.Posted)
                .SelectMany(g => g.Lines).Sum(l => (decimal?)l.AcceptedQuantity) ?? 0
        }).Select(x => new OrderListItem(x.Order.Id, x.Order.Reference, x.Order.Title, x.Supplier, x.Department, x.Order.Status, x.Version.Total,
            x.Version.ExpectedDeliveryDate, x.Order.CreatedAt, x.Order.IssuedAt, x.Version.Quantity, x.Accepted)).ToPageAsync(list, ct);
    }

    public async Task<OrderDto> GetAsync(Guid id, CancellationToken ct)
    {
        var o = await Db.PurchaseOrders.AsNoTracking().VisibleTo(uc.User).Include(x => x.Department).Include(x => x.Requisition).Include(x => x.Rfq)
            .Include(x => x.Versions).ThenInclude(v => v.Lines).ThenInclude(l => l.Unit)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw Fail.NotFound("Purchase order");
        var progress = await OrderProgress.LoadAsync(Db, id, null, ct);
        var names = await Db.NamesAsync([o.CreatedById], ct);
        var supplier = uc.User.SupplierId is not null;
        var receipts = await Db.GoodsReceipts.AsNoTracking().VisibleTo(uc.User).Where(g => g.PurchaseOrderId == id).OrderBy(g => g.CreatedAt)
            .Select(g => new LinkedReceipt(g.Id, g.Reference, g.Status.ToString(), g.ReceivedDate, g.Lines.Sum(l => l.AcceptedQuantity), g.Lines.Sum(l => l.RejectedQuantity)))
            .ToListAsync(ct);
        var invoices = !uc.User.Can(Permissions.InvoicesView) ? [] : await Db.Invoices.AsNoTracking().VisibleTo(uc.User)
            .Where(i => i.PurchaseOrderId == id).OrderBy(i => i.CreatedAt)
            .Select(i => new LinkedInvoice(i.Id, i.Reference, i.SupplierInvoiceNo, i.Status.ToString(), i.Total, i.PaidAmount)).ToListAsync(ct);
        // Suppliers see only versions that were actually issued to them, and nothing about internal documents.
        var versions = o.Versions.Where(v => !supplier || v.IssuedAt is not null).OrderByDescending(v => v.VersionNo).Select(v => VersionDto(v, progress)).ToList();
        var pending = supplier ? null : o.PendingAmendment;
        return new OrderDto(o.Id, o.Reference, o.Title, o.Status, o.StatusReason, o.SupplierId, o.Department!.Name,
            supplier ? null : o.RequisitionId, supplier ? null : o.Requisition!.Reference, supplier ? null : o.RfqId, supplier ? null : o.Rfq!.Reference,
            supplier ? "" : names.Of(o.CreatedById), o.CreatedAt, o.IssuedAt, o.AcknowledgedAt, o.ClosedAt, o.IsShortClosed,
            supplier ? null : o.OutstandingCommitment, o.PaidAmount, VersionDto(o.Current, progress), pending is null ? null : VersionDto(pending, progress),
            versions, receipts, invoices, supplier ? [] : await approvals.ForDocumentAsync(id, ct), Actions(o, progress, invoices), o.RowVersion);
    }

    public Task<OrderDto> CreateAsync(CreateOrderRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await Db.LockAsync<Rfq>(request.RfqId, ct);
        var rfq = await Db.Rfqs.Include(r => r.Lines).Include(r => r.Requisition).FirstOrDefaultAsync(r => r.Id == request.RfqId, ct) ?? throw Fail.NotFound("RFQ");
        var award = await Db.Awards.Include(a => a.Supplier).FirstOrDefaultAsync(a => a.RfqId == rfq.Id && a.Status == AwardStatus.Approved, ct)
            ?? throw Fail.Conflict("po.no_award", "This RFQ has no approved award.");
        if (await Db.PurchaseOrders.AnyAsync(o => o.RfqId == rfq.Id && o.Status != PurchaseOrderStatus.Cancelled, ct))
            throw Fail.Conflict("po.exists", "This award already has a purchase order.");
        var quote = await Db.Quotations.Where(q => q.Id == award.QuotationId).SelectMany(q => q.Versions).Include(v => v.Lines)
            .FirstAsync(v => v.Id == award.QuotationVersionId, ct);
        var department = await Db.Departments.Where(d => d.Id == rfq.DepartmentId).Select(d => d.Name).FirstAsync(ct);
        var delivery = new DeliveryDetails(
            string.IsNullOrWhiteSpace(request.DeliveryAddress) ? $"{department} Department, main receiving bay" : request.DeliveryAddress,
            request.ExpectedDeliveryDate ?? uc.Today.AddDays(quote.DeliveryDays), request.Terms ?? quote.Terms ?? "");
        var order = new PurchaseOrder(await Db.NextReferenceAsync("PO", ct), award, rfq, quote, award.Supplier!, rfq.Requisition!.BudgetAllocationId!.Value,
            delivery, uc.User.UserId, uc.Now);
        Db.PurchaseOrders.Add(order);
        await uc.CommitStepAsync("order.created", order, order.Reference, ct);
        return await GetAsync(order.Id, ct);
    }, ct);

    public Task<OrderDto> UpdateAsync(Guid id, UpdateOrderRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async order =>
    {
        order.UpdateDraft(new DeliveryDetails(request.DeliveryAddress ?? "", request.ExpectedDeliveryDate, request.Terms ?? ""), uc.Now);
        await uc.CommitStepAsync("order.updated", order, order.Reference, ct);
    }, ct);

    public Task<OrderDto> SubmitAsync(Guid id, VersionedRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("order.submit", new { id, request }, async () =>
        {
            var order = await LoadLockedAsync(id, request.RowVersion, ct);
            order.SubmitForApproval(uc.Now);
            await StartApprovalAsync(order, order.Current, ApprovalDocumentType.PurchaseOrder, ct);
            await uc.CommitStepAsync("order.submitted", order, order.Reference, ct);
            return await GetAsync(id, ct);
        }, ct);

    /// <summary>Issues an approved order or an approved amendment. The budget moves in the same transaction.</summary>
    public Task<OrderDto> IssueAsync(Guid id, VersionedRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("order.issue", new { id, request }, async () =>
        {
            var order = await LoadLockedAsync(id, request.RowVersion, ct);
            if (order.PendingAmendment is not null)
            {
                var progress = await OrderProgress.LoadAsync(Db, id, null, ct);
                await CheckBilledAsync(id, order.PendingAmendment.Total, ct);
                var delta = order.IssueAmendment(progress, uc.Now);
                var allocation = await budgets.LoadLockedAsync(order.BudgetAllocationId, ct);
                allocation.AdjustCommitment(delta, budgets.Source("PurchaseOrder", id, order.Reference, $"Amendment {order.CurrentVersionNo}"));
                uc.Notify.Supplier(order.SupplierId, "Purchase order amended", $"{order.Reference} version {order.CurrentVersionNo} needs your acknowledgement.", Link(id));
                await uc.CommitStepAsync("order.amendment_issued", order, order.Reference, ct, order.Current.ChangeReason);
                return await GetAsync(id, ct);
            }

            await Db.LockAsync<Requisition>(order.RequisitionId, ct);
            var requisition = await Db.Requisitions.FirstAsync(r => r.Id == order.RequisitionId, ct);
            order.Issue(uc.Now);
            var budget = await budgets.LoadLockedAsync(order.BudgetAllocationId, ct);
            budget.Commit(requisition.ReservedAmount, order.Current.Total, budgets.Source("PurchaseOrder", id, order.Reference));
            requisition.ConsumeReservation();
            uc.Notify.Supplier(order.SupplierId, "New purchase order", $"{order.Reference} for {Money.Format(order.Current.Total)} needs your acknowledgement.", Link(id));
            uc.Notify.Users([requisition.RequesterId], "Order placed", $"{requisition.Reference} is now on order.", $"/requisitions/{requisition.Id}");
            await uc.CommitStepAsync("order.issued", order, order.Reference, ct);
            return await GetAsync(id, ct);
        }, ct);

    public Task<OrderDto> AcknowledgeAsync(Guid id, VersionedRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async order =>
    {
        order.Acknowledge(uc.Now);
        uc.Notify.Users([order.CreatedById], "Order acknowledged", $"{order.Reference} was acknowledged by the supplier.", Link(id));
        await uc.CommitStepAsync("order.acknowledged", order, order.Reference, ct);
    }, ct);

    public Task<OrderDto> DeclineAsync(Guid id, ReasonRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async order =>
    {
        order.Decline(request.Reason ?? "", uc.Now);
        uc.Notify.Role(Roles.ProcurementOfficer, "Order declined by supplier", $"{order.Reference}: {request.Reason}", Link(id));
        await uc.CommitStepAsync("order.declined", order, order.Reference, ct, request.Reason);
    }, ct);

    public Task<OrderDto> AmendAsync(Guid id, AmendOrderRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async order =>
    {
        var progress = await OrderProgress.LoadAsync(Db, id, null, ct);
        var version = order.Amend(request.Reason ?? "", new DeliveryDetails(request.DeliveryAddress ?? "", request.ExpectedDeliveryDate, request.Terms ?? ""),
            request.ShippingAmount, [.. (request.Lines ?? []).Select(l => new AmendedLine(l.LineNo, l.Quantity, l.UnitPrice))], progress, uc.User.UserId, uc.Now);
        await CheckBilledAsync(id, version.Total, ct);
        await StartApprovalAsync(order, version, ApprovalDocumentType.PurchaseOrderAmendment, ct);
        await uc.CommitStepAsync("order.amendment_proposed", order, order.Reference, ct, request.Reason);
    }, ct);

    public Task<OrderDto> CloseAsync(Guid id, CloseOrderRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async order =>
    {
        var progress = await OrderProgress.LoadAsync(Db, id, null, ct);
        // A supplier's unsent draft does not hold up closing. It can no longer be submitted afterwards.
        var settled = !await Db.Invoices.AnyAsync(i => i.PurchaseOrderId == id && i.Status != InvoiceStatus.Paid
            && i.Status != InvoiceStatus.Rejected && i.Status != InvoiceStatus.Draft, ct);
        var residual = order.Close(request.ShortClose, request.Reason, progress, settled, uc.Now);
        if (residual > 0)
        {
            var budget = await budgets.LoadLockedAsync(order.BudgetAllocationId, ct);
            budget.AdjustCommitment(-residual, budgets.Source("PurchaseOrder", id, order.Reference, "Released on close"));
        }
        uc.Notify.Supplier(order.SupplierId, "Purchase order closed", $"{order.Reference} is complete.", Link(id));
        await uc.CommitStepAsync(order.IsShortClosed ? "order.short_closed" : "order.closed", order, order.Reference, ct, request.Reason);
    }, ct);

    public Task<OrderDto> CancelAsync(Guid id, CancelOrderRequest request, CancellationToken ct) => ChangeAsync(id, request.RowVersion, async order =>
    {
        var active = await Db.GoodsReceipts.AnyAsync(g => g.PurchaseOrderId == id && g.Status == Domain.Receiving.GoodsReceiptStatus.Posted, ct)
            || await Db.Invoices.AnyAsync(i => i.PurchaseOrderId == id && i.Status != InvoiceStatus.Rejected, ct);
        var wasIssued = order.IssuedAt is not null;
        var release = order.Cancel(request.Reason ?? "", active, uc.Now);
        await workflow.CancelOpenAsync(id, ct);
        await Db.LockAsync<Requisition>(order.RequisitionId, ct);
        var requisition = await Db.Requisitions.FirstAsync(r => r.Id == order.RequisitionId, ct);
        var budget = await budgets.LoadLockedAsync(order.BudgetAllocationId, ct);
        var source = budgets.Source("PurchaseOrder", id, order.Reference, request.Reason);
        if (request.ReopenSourcing)
        {
            if (release > 0)
            {
                budget.ReopenReservation(release, source);
                requisition.RestoreReservation(release);
            }
            var rfq = await Db.Rfqs.FirstAsync(r => r.Id == order.RfqId, ct);
            var award = await Db.Awards.FirstAsync(a => a.Id == order.AwardId, ct);
            rfq.ReopenForAward(uc.Now);
            award.Supersede($"Order {order.Reference} was cancelled: {request.Reason}");
            uc.Audit.Event("rfq.reopened", nameof(Rfq), rfq.Id, rfq.Reference, request.Reason);
        }
        else
        {
            budget.AdjustCommitment(-release, source);
            budget.ReleaseReservation(requisition.ReservedAmount, source);
            requisition.ConsumeReservation();
        }
        if (wasIssued) uc.Notify.Supplier(order.SupplierId, "Purchase order cancelled", $"{order.Reference} was cancelled: {request.Reason}", Link(id));
        await uc.CommitStepAsync("order.cancelled", order, order.Reference, ct, request.Reason);
    }, ct);

    public async Task<IReadOnlyList<HistoryItem>> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (uc.User.SupplierId is not null || !await Db.PurchaseOrders.VisibleTo(uc.User).AnyAsync(o => o.Id == id, ct)) throw Fail.NotFound("Purchase order");
        return await history.ForAsync(id, ct);
    }

    public static string Link(Guid id) => $"/purchase-orders/{id}";

    private OrderActions Actions(PurchaseOrder o, List<LineProgress> progress, List<LinkedInvoice> invoices)
    {
        var manage = uc.User.Can(Permissions.OrdersManage);
        var respond = uc.User.Can(Permissions.OrdersRespond);
        var pending = o.PendingAmendment;
        var active = progress.Any(p => p.Accepted > 0) || invoices.Any(i => i.Status != nameof(InvoiceStatus.Rejected));
        var billed = progress.All(p => p.Invoiced >= p.Accepted);
        var settled = invoices.All(i => i.Status is nameof(InvoiceStatus.Paid) or nameof(InvoiceStatus.Rejected));
        return new OrderActions(
            Edit: manage && o.Status == PurchaseOrderStatus.Draft,
            Submit: manage && o.Status == PurchaseOrderStatus.Draft,
            Issue: manage && o.Status == PurchaseOrderStatus.PendingApproval && o.Current.Status == PurchaseOrderVersionStatus.Approved,
            Amend: manage && pending is null && (o.IsWithSupplier || o.Status == PurchaseOrderStatus.Declined),
            IssueAmendment: manage && pending?.Status == PurchaseOrderVersionStatus.Approved,
            Cancel: manage && !active && o.Status is (PurchaseOrderStatus.Draft or PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Issued
                or PurchaseOrderStatus.Acknowledged or PurchaseOrderStatus.Declined),
            Close: manage && o.Status == PurchaseOrderStatus.Received && billed && settled && pending is null,
            ShortClose: manage && o.Status == PurchaseOrderStatus.PartiallyReceived && billed && settled && pending is null,
            Acknowledge: respond && (o.Status == PurchaseOrderStatus.Issued || (o.Status == PurchaseOrderStatus.PartiallyReceived && o.AcknowledgedAt is null)),
            Decline: respond && o.Status == PurchaseOrderStatus.Issued,
            Receive: uc.User.Can(Permissions.ReceiptsManage) && o.IsWithSupplier,
            Invoice: uc.User.Can(Permissions.InvoicesSubmit) && o.CanInvoice && !billed);
    }

    private async Task CheckBilledAsync(Guid orderId, decimal newTotal, CancellationToken ct)
    {
        var billed = await OrderProgress.BilledAsync(Db, orderId, null, ct);
        if (newTotal < billed.Total)
            throw Fail.Rule("po.below_billed", $"The amended total cannot drop below the {Money.Format(billed.Total)} already invoiced.");
    }

    private async Task StartApprovalAsync(PurchaseOrder order, PurchaseOrderVersion version, ApprovalDocumentType type, CancellationToken ct)
    {
        var requesterId = await Db.Requisitions.Where(r => r.Id == order.RequisitionId).Select(r => r.RequesterId).FirstAsync(ct);
        await workflow.StartAsync(new ApprovalSubject(type, order.Id, order.Reference, $"{order.Title} from {version.SupplierName}", version.Total,
            order.DepartmentId, requesterId, Link(order.Id)), ct);
    }

    private Task<OrderDto> ChangeAsync(Guid id, byte[]? rowVersion, Func<PurchaseOrder, Task> change, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await change(await LoadLockedAsync(id, rowVersion, ct));
        return await GetAsync(id, ct);
    }, ct);

    private async Task<PurchaseOrder> LoadLockedAsync(Guid id, byte[]? rowVersion, CancellationToken ct)
    {
        await Db.LockAsync<PurchaseOrder>(id, ct);
        var order = await Db.PurchaseOrders.VisibleTo(uc.User).Include(o => o.Versions).ThenInclude(v => v.Lines)
            .FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw Fail.NotFound("Purchase order");
        UseCase.Expect(order, rowVersion);
        return order;
    }

    internal static OrderVersionDto VersionDto(PurchaseOrderVersion v, IReadOnlyCollection<LineProgress> progress) =>
        new(v.VersionNo, v.Status, v.ChangeReason, v.SupplierName, v.SupplierRegistrationNo, v.SupplierContact, v.SupplierEmail, v.SupplierPhone,
            v.SupplierAddress, v.DeliveryAddress, v.ExpectedDeliveryDate, v.Terms, v.PaymentTermDays, v.WarrantyMonths, v.Subtotal, v.TaxTotal,
            v.ShippingAmount, v.Total, v.CreatedAt, v.ApprovedAt, v.IssuedAt,
            [.. v.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var p = progress.FirstOrDefault(x => x.LineNo == l.LineNo) ?? new LineProgress(l.LineNo, 0, 0, 0);
                return new OrderLineDto(l.LineNo, l.Description, l.Specification, l.Unit!.Code, l.Quantity, l.UnitPrice, l.TaxRate, l.NetAmount,
                    l.TaxAmount, p.Accepted, p.Rejected, p.Invoiced);
            })]);
}

public sealed class PurchaseOrderApprovalHandler(UseCase uc, BudgetService budgets) : IApprovalHandler
{
    public bool Handles(ApprovalDocumentType type) => type is ApprovalDocumentType.PurchaseOrder or ApprovalDocumentType.PurchaseOrderAmendment;
    public string LinkFor(ApprovalInstance approval) => PurchaseOrderService.Link(approval.DocumentId);

    public async Task OnDecidedAsync(ApprovalInstance approval, ApprovalDecisionKind kind, string? reason, CancellationToken ct)
    {
        if (approval.Status == ApprovalStatus.Pending) return;
        await uc.Db.LockAsync<PurchaseOrder>(approval.DocumentId, ct);
        var order = await uc.Db.PurchaseOrders.Include(o => o.Versions).ThenInclude(v => v.Lines).FirstAsync(o => o.Id == approval.DocumentId, ct);
        var amendment = approval.DocumentType == ApprovalDocumentType.PurchaseOrderAmendment;
        var link = LinkFor(approval);
        if (approval.Status == ApprovalStatus.Approved)
        {
            if (!amendment) await ReserveShortfallAsync(order, ct);
            order.MarkApproved(amendment ? order.PendingAmendment!.VersionNo : order.CurrentVersionNo, uc.Now);
            uc.Notify.Users([order.CreatedById], amendment ? "Amendment approved" : "Order approved", $"{order.Reference} is ready to issue.", link);
            await uc.CommitStepAsync(amendment ? "order.amendment_approved" : "order.approved", order, order.Reference, ct, reason);
            return;
        }
        if (amendment) order.RejectAmendment(order.PendingAmendment!.VersionNo, uc.Now);
        else order.ReturnToDraft(reason!, uc.Now);
        uc.Notify.Users([order.CreatedById], amendment ? "Amendment not approved" : "Order not approved", $"{order.Reference}: {reason}", link);
        await uc.CommitStepAsync(amendment ? "order.amendment_rejected" : "order.returned", order, order.Reference, ct, reason);
    }

    /// <summary>When the order costs more than was reserved, this approval is also the budget reapproval.</summary>
    private async Task ReserveShortfallAsync(PurchaseOrder order, CancellationToken ct)
    {
        await uc.Db.LockAsync<Requisition>(order.RequisitionId, ct);
        var requisition = await uc.Db.Requisitions.FirstAsync(r => r.Id == order.RequisitionId, ct);
        var shortfall = order.Current.Total - requisition.ReservedAmount;
        if (shortfall <= 0) return;
        var budget = await budgets.LoadLockedAsync(order.BudgetAllocationId, ct);
        budget.Reserve(shortfall, budgets.Source("PurchaseOrder", order.Id, order.Reference, "Budget reapproval for order above estimate"));
        requisition.IncreaseReservation(shortfall);
    }
}
