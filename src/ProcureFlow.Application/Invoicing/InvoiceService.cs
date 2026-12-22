using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Budgets;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.Application.Invoicing;

public sealed record InvoiceListItem(
    Guid Id, string Reference, string SupplierInvoiceNo, string SupplierName, Guid PurchaseOrderId, string OrderReference, InvoiceStatus Status,
    decimal Total, decimal PaidAmount, decimal OutstandingAmount, DateOnly InvoiceDate, DateTimeOffset CreatedAt, DateTimeOffset? PaymentApprovedAt);

public sealed record InvoiceLineDto(
    int LineNo, string Description, string UnitCode, decimal OrderedQuantity, decimal OrderedUnitPrice, decimal OrderedTaxRate,
    decimal AcceptedQuantity, decimal BilledElsewhere, decimal Quantity, decimal UnitPrice, decimal TaxRate, decimal NetAmount, decimal TaxAmount);

public sealed record MatchResultDto(int? LineNo, MatchCheck Check, decimal Expected, decimal Actual, bool Passed, bool CanBeAccepted, string Message);
public sealed record PaymentDto(
    Guid Id, string Reference, decimal Amount, DateOnly PaidOn, string Method, string ExternalReference, string? Notes, string RecordedBy, DateTimeOffset RecordedAt);

public sealed record InvoiceDto(
    Guid Id, string Reference, string SupplierInvoiceNo, DateOnly InvoiceDate, Guid SupplierId, string SupplierName, Guid PurchaseOrderId,
    string OrderReference, string OrderTitle, InvoiceStatus Status, string? StatusReason, decimal Subtotal, decimal TaxTotal, decimal ShippingAmount,
    decimal RoundingAdjustment, decimal Total, decimal PaidAmount, decimal OutstandingAmount, decimal OrderTotal, decimal OrderShipping,
    string? VarianceAcceptedReason, string? VarianceAcceptedBy, string? PaymentApprovedBy, DateTimeOffset? PaymentApprovedAt,
    DateTimeOffset CreatedAt, DateTimeOffset? SubmittedAt, int MatchRunNo, DateOnly? DueDate, IReadOnlyList<InvoiceLineDto> Lines,
    IReadOnlyList<MatchResultDto> MatchResults, IReadOnlyList<PaymentDto> Payments, IReadOnlyList<ApprovalDto> Approvals,
    bool CanEdit, bool CanMatch, bool CanResolve, bool CanAcceptVariance, bool CanRecordPayment, byte[] RowVersion);

public sealed record BillableLine(int LineNo, string Description, string UnitCode, decimal Accepted, decimal Billed, decimal Billable, decimal UnitPrice, decimal TaxRate);

/// <summary>What a supplier may still bill, with a rounding figure that keeps the last partial invoice inside the order total.</summary>
public sealed record BillingProposal(
    Guid PurchaseOrderId, string OrderReference, string Title, IReadOnlyList<BillableLine> Lines, decimal ShippingRemaining, decimal CommitmentRemaining,
    decimal RoundingAdjustment);

public sealed record SaveInvoiceLine(int LineNo, decimal Quantity, decimal UnitPrice, decimal TaxRate);
public sealed record SaveInvoiceRequest(
    Guid PurchaseOrderId, string? SupplierInvoiceNo, DateOnly InvoiceDate, decimal ShippingAmount, decimal RoundingAdjustment,
    IReadOnlyList<SaveInvoiceLine>? Lines, byte[]? RowVersion);

public enum ExceptionResolution { AcceptVariance, RequestCorrection, Reject }
public sealed record ResolveExceptionRequest(ExceptionResolution Resolution, string? Reason, byte[]? RowVersion);

public sealed record RecordPaymentRequest(
    decimal Amount, DateOnly PaidOn, string? Method, string? ExternalReference, string? Notes, byte[]? RowVersion);

public sealed class InvoiceService(UseCase uc, ApprovalWorkflow workflow, ApprovalService approvals, BudgetService budgets, HistoryService history)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<InvoiceListItem>> ListAsync(ListQuery list, Guid? purchaseOrderId, CancellationToken ct)
    {
        var query = Db.Invoices.AsNoTracking().VisibleTo(uc.User);
        if (list.Statuses<InvoiceStatus>() is { Length: > 0 } statuses) query = query.Where(i => statuses.Contains(i.Status));
        if (purchaseOrderId is not null) query = query.Where(i => i.PurchaseOrderId == purchaseOrderId);
        if (list.DepartmentId is { } department) query = query.Where(i => i.PurchaseOrder!.DepartmentId == department);
        if (list.Term is { } term)
            query = query.Where(i => i.Reference.Contains(term) || i.SupplierInvoiceNo.Contains(term) || i.Supplier!.Name.Contains(term) || i.PurchaseOrder!.Reference.Contains(term));
        return await query.SortBy(list.Sort, "-createdAt", new()
        {
            ["createdAt"] = i => i.CreatedAt,
            ["reference"] = i => i.Reference,
            ["supplier"] = i => i.Supplier!.Name,
            ["invoiceDate"] = i => i.InvoiceDate,
            ["total"] = i => i.Total,
            ["status"] = i => i.Status
        }).Select(i => new InvoiceListItem(i.Id, i.Reference, i.SupplierInvoiceNo, i.Supplier!.Name, i.PurchaseOrderId, i.PurchaseOrder!.Reference,
            i.Status, i.Total, i.PaidAmount, i.Total - i.PaidAmount, i.InvoiceDate, i.CreatedAt, i.PaymentApprovedAt)).ToPageAsync(list, ct);
    }

    /// <summary>Invoices that have reached the payment stage.</summary>
    public Task<PagedResult<InvoiceListItem>> ListPayableAsync(ListQuery list, CancellationToken ct)
    {
        InvoiceStatus[] payable = [InvoiceStatus.PendingPaymentApproval, InvoiceStatus.ApprovedForPayment, InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid];
        var asked = list.Statuses<InvoiceStatus>().Intersect(payable).ToArray();
        return ListAsync(list with { Status = string.Join(',', asked.Length > 0 ? asked : payable) }, null, ct);
    }

    public async Task<InvoiceDto> GetAsync(Guid id, CancellationToken ct)
    {
        var i = await Db.Invoices.AsNoTracking().VisibleTo(uc.User).Include(x => x.Lines).Include(x => x.MatchResults).Include(x => x.Supplier)
            .Include(x => x.PurchaseOrder!).ThenInclude(o => o.Versions).ThenInclude(v => v.Lines).ThenInclude(l => l.Unit)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw Fail.NotFound("Invoice");
        var order = i.PurchaseOrder!;
        var progress = await OrderProgress.LoadAsync(Db, order.Id, id, ct);
        var payments = await Db.Payments.AsNoTracking().Where(p => p.InvoiceId == id).OrderBy(p => p.RecordedAt).ToListAsync(ct);
        var names = await Db.NamesAsync([i.VarianceAcceptedById, i.PaymentApprovedById, .. payments.Select(p => (Guid?)p.RecordedById)], ct);
        var internalUser = uc.User.SupplierId is null;
        var latest = i.MatchResults.Where(m => m.RunNo == i.MatchRunNo).OrderBy(m => m.LineNo ?? int.MaxValue).ThenBy(m => m.Check).ToList();
        var review = uc.User.Can(Permissions.InvoicesReview);
        return new InvoiceDto(i.Id, i.Reference, i.SupplierInvoiceNo, i.InvoiceDate, i.SupplierId, i.Supplier!.Name, order.Id, order.Reference, order.Title,
            i.Status, i.StatusReason, i.Subtotal, i.TaxTotal, i.ShippingAmount, i.RoundingAdjustment, i.Total, i.PaidAmount, i.OutstandingAmount,
            order.Current.Total, order.Current.ShippingAmount, internalUser ? i.VarianceAcceptedReason : null,
            internalUser && i.VarianceAcceptedById is not null ? names.Of(i.VarianceAcceptedById) : null,
            internalUser && i.PaymentApprovedById is not null ? names.Of(i.PaymentApprovedById) : null, i.PaymentApprovedAt, i.CreatedAt, i.SubmittedAt,
            i.MatchRunNo, i.InvoiceDate.AddDays(order.Current.PaymentTermDays),
            [.. i.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var o = order.Current.Lines.Single(x => x.LineNo == l.LineNo);
                var p = progress.Single(x => x.LineNo == l.LineNo);
                return new InvoiceLineDto(l.LineNo, o.Description, o.Unit!.Code, o.Quantity, o.UnitPrice, o.TaxRate, p.Accepted, p.Invoiced,
                    l.Quantity, l.UnitPrice, l.TaxRate, l.NetAmount, l.TaxAmount);
            })],
            [.. latest.Select(m => new MatchResultDto(m.LineNo, m.Check, m.Expected, m.Actual, m.Passed, m.CanBeAccepted, m.Message))],
            [.. payments.Select(p => new PaymentDto(p.Id, p.Reference, p.Amount, p.PaidOn, p.Method, p.ExternalReference, internalUser ? p.Notes : null,
                internalUser ? names.Of(p.RecordedById) : "", p.RecordedAt))],
            internalUser ? await approvals.ForDocumentAsync(id, ct) : [],
            uc.User.Can(Permissions.InvoicesSubmit) && i.IsEditable, review && i.Status == InvoiceStatus.Exception,
            review && i.Status is (InvoiceStatus.Exception or InvoiceStatus.CorrectionRequired),
            review && i.Status == InvoiceStatus.Exception && latest.Where(m => !m.Passed).All(m => m.CanBeAccepted),
            uc.User.Can(Permissions.PaymentsRecord) && i.Status is (InvoiceStatus.ApprovedForPayment or InvoiceStatus.PartiallyPaid)
                && i.PaymentApprovedById != uc.User.UserId, i.RowVersion);
    }

    public async Task<BillingProposal> ProposeAsync(Guid orderId, CancellationToken ct)
    {
        var order = await Db.PurchaseOrders.AsNoTracking().VisibleTo(uc.User).Include(o => o.Versions).ThenInclude(v => v.Lines).ThenInclude(l => l.Unit)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct) ?? throw Fail.NotFound("Purchase order");
        var progress = await OrderProgress.LoadAsync(Db, orderId, null, ct);
        var billed = await OrderProgress.BilledAsync(Db, orderId, null, ct);
        var lines = order.Current.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var p = progress.Single(x => x.LineNo == l.LineNo);
            return new BillableLine(l.LineNo, l.Description, l.Unit!.Code, p.Accepted, p.Invoiced, p.Accepted - p.Invoiced, l.UnitPrice, l.TaxRate);
        }).ToList();
        var shipping = order.Current.ShippingAmount - billed.Shipping;
        var remaining = order.Current.Total - billed.Total;
        var full = lines.Sum(l => { var net = Money.LineNet(l.Billable, l.UnitPrice); return net + Money.Tax(net, l.TaxRate); }) + shipping;
        var overshoot = remaining - full;
        return new BillingProposal(order.Id, order.Reference, order.Title, lines, shipping, remaining, overshoot is < 0 and > -1 ? overshoot : 0);
    }

    public Task<InvoiceDto> CreateAsync(SaveInvoiceRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var order = await LoadOrderLockedAsync(request.PurchaseOrderId, ct);
        await CheckNumberAsync(order.SupplierId, request.SupplierInvoiceNo, null, ct);
        var invoice = new Invoice(await Db.NextReferenceAsync("INV", ct), order, request.SupplierInvoiceNo ?? "", request.InvoiceDate, request.ShippingAmount,
            request.RoundingAdjustment, Lines(request), uc.User.UserId, uc.Now);
        Db.Invoices.Add(invoice);
        await uc.CommitStepAsync("invoice.created", invoice, invoice.Reference, ct);
        return await GetAsync(invoice.Id, ct);
    }, ct);

    public Task<InvoiceDto> UpdateAsync(Guid id, SaveInvoiceRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var (invoice, order) = await LoadLockedAsync(id, request.RowVersion, ct);
        await CheckNumberAsync(order.SupplierId, request.SupplierInvoiceNo, id, ct);
        invoice.Update(order, request.SupplierInvoiceNo ?? "", request.InvoiceDate, request.ShippingAmount, request.RoundingAdjustment, Lines(request), uc.Now);
        await uc.CommitStepAsync("invoice.updated", invoice, invoice.Reference, ct);
        return await GetAsync(id, ct);
    }, ct);

    /// <summary>Submits and matches under the order lock, so concurrent invoices cannot both claim the same receipt.</summary>
    public Task<InvoiceDto> SubmitAsync(Guid id, VersionedRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("invoice.submit", new { id, request }, async () =>
        {
            var (invoice, order) = await LoadLockedAsync(id, request.RowVersion, ct);
            if (!order.CanInvoice) throw Fail.Conflict("invoice.order_not_invoiceable", "This order is no longer open for invoicing.");
            invoice.Submit(uc.Now);
            await uc.CommitStepAsync("invoice.submitted", invoice, invoice.Reference, ct);
            await MatchAsync(invoice, order, ct);
            return await GetAsync(id, ct);
        }, ct);

    public Task<InvoiceDto> RematchAsync(Guid id, VersionedRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var (invoice, order) = await LoadLockedAsync(id, request.RowVersion, ct);
        if (invoice.Status != InvoiceStatus.Exception) throw Fail.Transition("invoice", invoice.Status, "match");
        await MatchAsync(invoice, order, ct);
        return await GetAsync(id, ct);
    }, ct);

    public Task<InvoiceDto> ResolveAsync(Guid id, ResolveExceptionRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var (invoice, order) = await LoadLockedAsync(id, request.RowVersion, ct);
        var link = Link(id);
        switch (request.Resolution)
        {
            case ExceptionResolution.AcceptVariance:
                // Receipts or other invoices may have moved since the exception was raised, so check again first.
                if (invoice.Status != InvoiceStatus.Exception) throw Fail.Transition("invoice", invoice.Status, "accept the variance on");
                var billed = await OthersAsync(order.Id, id, ct);
                if (invoice.Match(order, await OrderProgress.LoadAsync(Db, order.Id, id, ct), billed.Total, billed.Shipping, uc.Now))
                    throw Fail.Conflict("invoice.now_matches", "This invoice now matches. Run matching again instead of accepting a variance.");
                invoice.AcceptVariance(request.Reason ?? "", uc.User.UserId, uc.Now);
                await uc.CommitStepAsync("invoice.variance_accepted", invoice, invoice.Reference, ct, request.Reason);
                await RequestPaymentApprovalAsync(invoice, order, ct);
                break;
            case ExceptionResolution.RequestCorrection:
                invoice.RequestCorrection(request.Reason ?? "", uc.Now);
                uc.Notify.Supplier(invoice.SupplierId, "Invoice needs correction", $"{invoice.SupplierInvoiceNo}: {request.Reason}", link);
                await uc.CommitStepAsync("invoice.correction_requested", invoice, invoice.Reference, ct, request.Reason);
                break;
            default:
                invoice.Reject(request.Reason ?? "", uc.Now);
                uc.Notify.Supplier(invoice.SupplierId, "Invoice rejected", $"{invoice.SupplierInvoiceNo}: {request.Reason}", link);
                await uc.CommitStepAsync("invoice.rejected", invoice, invoice.Reference, ct, request.Reason);
                break;
        }
        return await GetAsync(id, ct);
    }, ct);

    public Task<InvoiceDto> RecordPaymentAsync(Guid id, RecordPaymentRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("payment.record", new { id, request }, async () =>
        {
            var (invoice, order) = await LoadLockedAsync(id, request.RowVersion, ct);
            var externalReference = request.ExternalReference?.Trim() ?? "";
            if (await Db.Payments.AnyAsync(p => p.ExternalReference == externalReference, ct))
                throw Fail.Conflict("payment.duplicate_reference", "This payment reference is already recorded.");
            var payment = invoice.RecordPayment(await Db.NextReferenceAsync("PAY", ct), request.Amount, request.PaidOn, request.Method ?? "", externalReference,
                request.Notes, uc.User.UserId, uc.Now);
            Db.Payments.Add(payment);
            order.RecordPayment(payment.Amount);
            var budget = await budgets.LoadLockedAsync(order.BudgetAllocationId, ct);
            budget.Spend(payment.Amount, budgets.Source("Payment", payment.Id, payment.Reference, $"{invoice.Reference} for {order.Reference}"));
            uc.Audit.Record("payment.recorded", payment, payment.Reference);
            uc.Notify.Supplier(invoice.SupplierId, "Payment recorded", $"{Money.Format(payment.Amount)} was paid against {invoice.SupplierInvoiceNo}.", Link(id));
            await uc.CommitStepAsync(invoice.Status == InvoiceStatus.Paid ? "invoice.paid" : "invoice.partially_paid", invoice, invoice.Reference, ct);
            return await GetAsync(id, ct);
        }, ct);

    public async Task<IReadOnlyList<HistoryItem>> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (uc.User.SupplierId is not null || !await Db.Invoices.VisibleTo(uc.User).AnyAsync(i => i.Id == id, ct)) throw Fail.NotFound("Invoice");
        return await history.ForAsync(id, ct);
    }

    public static string Link(Guid id) => $"/invoices/{id}";

    private async Task MatchAsync(Invoice invoice, PurchaseOrder order, CancellationToken ct)
    {
        var billed = await OthersAsync(order.Id, invoice.Id, ct);
        var matched = invoice.Match(order, await OrderProgress.LoadAsync(Db, order.Id, invoice.Id, ct), billed.Total, billed.Shipping, uc.Now);
        await uc.CommitStepAsync(matched ? "invoice.matched" : "invoice.exception", invoice, invoice.Reference, ct, invoice.StatusReason);
        if (matched) await RequestPaymentApprovalAsync(invoice, order, ct);
        else
        {
            uc.Notify.Role(Roles.FinanceOfficer, "Invoice exception", $"{invoice.Reference} does not match {order.Reference}.", Link(invoice.Id));
            await Db.SaveChangesAsync(ct);
        }
    }

    private async Task RequestPaymentApprovalAsync(Invoice invoice, PurchaseOrder order, CancellationToken ct)
    {
        invoice.RequestPaymentApproval(uc.Now);
        var requesterId = await Db.Requisitions.Where(r => r.Id == order.RequisitionId).Select(r => r.RequesterId).FirstAsync(ct);
        await workflow.StartAsync(new ApprovalSubject(ApprovalDocumentType.Payment, invoice.Id, invoice.Reference,
            $"{order.Current.SupplierName}, {order.Reference}", invoice.Total, order.DepartmentId, requesterId, Link(invoice.Id)), ct);
        await uc.CommitStepAsync("invoice.payment_approval_requested", invoice, invoice.Reference, ct);
    }

    private Task<BilledTotals> OthersAsync(Guid orderId, Guid invoiceId, CancellationToken ct) => OrderProgress.BilledAsync(Db, orderId, invoiceId, ct);

    private async Task CheckNumberAsync(Guid supplierId, string? number, Guid? exceptId, CancellationToken ct)
    {
        var normalized = Invoice.Normalize(number ?? "");
        if (normalized.Length > 0 && await Db.Invoices.AnyAsync(i => i.SupplierId == supplierId && i.NormalizedInvoiceNo == normalized && i.Id != exceptId, ct))
            throw Fail.Conflict("invoice.duplicate_number", "You already submitted an invoice with this number.");
    }

    private async Task<(Invoice, PurchaseOrder)> LoadLockedAsync(Guid id, byte[]? rowVersion, CancellationToken ct)
    {
        var orderId = await Db.Invoices.VisibleTo(uc.User).Where(i => i.Id == id).Select(i => (Guid?)i.PurchaseOrderId).FirstOrDefaultAsync(ct)
            ?? throw Fail.NotFound("Invoice");
        var order = await LoadOrderLockedAsync(orderId, ct);
        var invoice = await Db.Invoices.Include(i => i.Lines).Include(i => i.MatchResults).FirstAsync(i => i.Id == id, ct);
        UseCase.Expect(invoice, rowVersion);
        return (invoice, order);
    }

    private async Task<PurchaseOrder> LoadOrderLockedAsync(Guid orderId, CancellationToken ct)
    {
        await Db.LockAsync<PurchaseOrder>(orderId, ct);
        return await Db.PurchaseOrders.VisibleTo(uc.User).Include(o => o.Versions).ThenInclude(v => v.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw Fail.NotFound("Purchase order");
    }

    private static List<InvoiceLineInput> Lines(SaveInvoiceRequest r) =>
        [.. (r.Lines ?? []).Select(l => new InvoiceLineInput(l.LineNo, l.Quantity, l.UnitPrice, l.TaxRate))];
}

public sealed class PaymentApprovalHandler(UseCase uc) : IApprovalHandler
{
    public bool Handles(ApprovalDocumentType type) => type == ApprovalDocumentType.Payment;
    public string LinkFor(ApprovalInstance approval) => InvoiceService.Link(approval.DocumentId);

    public async Task OnDecidedAsync(ApprovalInstance approval, ApprovalDecisionKind kind, string? reason, CancellationToken ct)
    {
        if (approval.Status == ApprovalStatus.Pending) return;
        var orderId = await uc.Db.Invoices.Where(i => i.Id == approval.DocumentId).Select(i => i.PurchaseOrderId).FirstAsync(ct);
        await uc.Db.LockAsync<PurchaseOrder>(orderId, ct);
        var invoice = await uc.Db.Invoices.FirstAsync(i => i.Id == approval.DocumentId, ct);
        var link = LinkFor(approval);
        if (approval.Status == ApprovalStatus.Approved)
        {
            var outstanding = await uc.Db.PurchaseOrders.Where(o => o.Id == orderId).Select(o => o.OutstandingCommitment).FirstAsync(ct);
            if (invoice.Total > outstanding) throw Fail.Rule("payment.commitment_exceeded", "This invoice exceeds what the order still has committed.");
            invoice.ApprovePayment(uc.User.UserId, uc.Now);
            uc.Notify.Role(Roles.FinanceOfficer, "Payment ready to record", $"{invoice.Reference} for {Money.Format(invoice.Total)} is approved.", "/payments");
            await uc.CommitStepAsync("invoice.payment_approved", invoice, invoice.Reference, ct, reason);
            return;
        }
        invoice.RefusePayment(reason!, uc.Now);
        uc.Notify.Role(Roles.FinanceOfficer, "Payment not approved", $"{invoice.Reference}: {reason}", link);
        await uc.CommitStepAsync("invoice.payment_refused", invoice, invoice.Reference, ct, reason);
    }
}
