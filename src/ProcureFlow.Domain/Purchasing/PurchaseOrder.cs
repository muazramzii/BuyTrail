using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Domain.Purchasing;

public enum PurchaseOrderStatus { Draft, PendingApproval, Issued, Acknowledged, PartiallyReceived, Received, Closed, Declined, Cancelled }
public enum PurchaseOrderVersionStatus { Draft, PendingApproval, Approved, Current, Superseded, Rejected }

public sealed record DeliveryDetails(string DeliveryAddress, DateOnly ExpectedDeliveryDate, string Terms);
public sealed record AmendedLine(int LineNo, decimal Quantity, decimal UnitPrice);

/// <summary>Quantities already recorded against an order line.</summary>
public sealed record LineProgress(int LineNo, decimal Accepted, decimal Rejected, decimal Invoiced);

public sealed class PurchaseOrder : Aggregate
{
    private readonly List<PurchaseOrderVersion> _versions = [];

    private PurchaseOrder() { }

    public PurchaseOrder(string reference, Award award, Rfq rfq, QuotationVersion quote, Supplier supplier, Guid budgetAllocationId,
        DeliveryDetails delivery, Guid userId, DateTimeOffset now)
    {
        if (award.Status != AwardStatus.Approved) throw Fail.Transition("award", award.Status, "order");
        Reference = reference;
        AwardId = award.Id;
        RfqId = rfq.Id;
        RequisitionId = rfq.RequisitionId;
        SupplierId = supplier.Id;
        DepartmentId = rfq.DepartmentId;
        BudgetAllocationId = budgetAllocationId;
        Title = rfq.Title;
        CreatedById = userId;
        CreatedAt = UpdatedAt = now;
        _versions.Add(PurchaseOrderVersion.FromQuote(Id, rfq, quote, supplier, delivery, userId, now));
    }

    public string Reference { get; private set; } = "";
    public string Title { get; private set; } = "";
    public Guid AwardId { get; private set; }
    public Award? Award { get; private set; }
    public Guid RfqId { get; private set; }
    public Rfq? Rfq { get; private set; }
    public Guid RequisitionId { get; private set; }
    public Requisition? Requisition { get; private set; }
    public Guid SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public Guid BudgetAllocationId { get; private set; }
    public BudgetAllocation? BudgetAllocation { get; private set; }
    public PurchaseOrderStatus Status { get; private set; } = PurchaseOrderStatus.Draft;
    public string? StatusReason { get; private set; }
    public int CurrentVersionNo { get; private set; } = 1;

    /// <summary>Commitment this order still holds in the budget: issued value less payments and releases.</summary>
    public decimal OutstandingCommitment { get; private set; }
    public decimal PaidAmount { get; private set; }
    public bool IsShortClosed { get; private set; }
    public Guid CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? IssuedAt { get; private set; }
    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public IReadOnlyCollection<PurchaseOrderVersion> Versions => _versions;

    public PurchaseOrderVersion Current => _versions.Single(v => v.VersionNo == CurrentVersionNo);
    public PurchaseOrderVersion? PendingAmendment =>
        _versions.FirstOrDefault(v => v.VersionNo > CurrentVersionNo
            && v.Status is (PurchaseOrderVersionStatus.PendingApproval or PurchaseOrderVersionStatus.Approved));

    public bool IsWithSupplier => Status is PurchaseOrderStatus.Issued or PurchaseOrderStatus.Acknowledged or PurchaseOrderStatus.PartiallyReceived;
    public bool CanInvoice => Status is PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received;

    public void UpdateDraft(DeliveryDetails delivery, DateTimeOffset now)
    {
        if (Status != PurchaseOrderStatus.Draft) throw Fail.Transition("purchase order", Status, "edit");
        Current.SetDelivery(delivery);
        UpdatedAt = now;
    }

    public void SubmitForApproval(DateTimeOffset now)
    {
        if (Status != PurchaseOrderStatus.Draft) throw Fail.Transition("purchase order", Status, "submit");
        Current.MarkPending();
        MoveTo(PurchaseOrderStatus.PendingApproval, null, now);
    }

    public void MarkApproved(int versionNo, DateTimeOffset now)
    {
        Version(versionNo).MarkApproved(now);
        UpdatedAt = now;
    }

    public void ReturnToDraft(string reason, DateTimeOffset now)
    {
        if (Status != PurchaseOrderStatus.PendingApproval) throw Fail.Transition("purchase order", Status, "return");
        Current.MarkDraft();
        MoveTo(PurchaseOrderStatus.Draft, reason, now);
    }

    public void Issue(DateTimeOffset now)
    {
        if (Status != PurchaseOrderStatus.PendingApproval) throw Fail.Transition("purchase order", Status, "issue");
        if (Current.Status != PurchaseOrderVersionStatus.Approved)
            throw Fail.Conflict("po.not_approved", "This order has not been approved yet.");
        Current.MarkCurrent(now);
        OutstandingCommitment = Current.Total;
        IssuedAt = now;
        MoveTo(PurchaseOrderStatus.Issued, null, now);
    }

    public void Acknowledge(DateTimeOffset now)
    {
        if (Status == PurchaseOrderStatus.PartiallyReceived && AcknowledgedAt is null)
        {
            AcknowledgedAt = UpdatedAt = now;
            return;
        }
        if (Status != PurchaseOrderStatus.Issued) throw Fail.Transition("purchase order", Status, "acknowledge");
        AcknowledgedAt = now;
        MoveTo(PurchaseOrderStatus.Acknowledged, null, now);
    }

    public void Decline(string reason, DateTimeOffset now)
    {
        if (Status != PurchaseOrderStatus.Issued) throw Fail.Transition("purchase order", Status, "decline");
        new Validator().Text(reason, "reason", "Reason", 1000).ThrowIfInvalid();
        MoveTo(PurchaseOrderStatus.Declined, reason.Trim(), now);
    }

    /// <summary>Drafts the next version. The issued version stays in force until the amendment is issued.</summary>
    public PurchaseOrderVersion Amend(string reason, DeliveryDetails delivery, decimal shippingAmount, IReadOnlyList<AmendedLine> lines,
        IReadOnlyCollection<LineProgress> progress, Guid userId, DateTimeOffset now)
    {
        if (!IsWithSupplier && Status != PurchaseOrderStatus.Declined) throw Fail.Transition("purchase order", Status, "amend");
        if (PendingAmendment is not null) throw Fail.Conflict("po.amendment_open", "Another amendment is already in progress.");
        new Validator().Text(reason, "reason", "Amendment reason", 1000, min: 5).ThrowIfInvalid();
        var next = PurchaseOrderVersion.Amend(Current, _versions.Max(v => v.VersionNo) + 1, reason, delivery, shippingAmount, lines, userId, now);
        next.CheckAgainst(Current, progress);
        next.MarkPending();
        _versions.Add(next);
        UpdatedAt = now;
        return next;
    }

    public void RejectAmendment(int versionNo, DateTimeOffset now)
    {
        Version(versionNo).MarkRejected();
        UpdatedAt = now;
    }

    /// <summary>Puts an approved amendment into force and returns the change in commitment.</summary>
    public decimal IssueAmendment(IReadOnlyCollection<LineProgress> progress, DateTimeOffset now)
    {
        var next = PendingAmendment ?? throw Fail.Conflict("po.no_amendment", "There is no amendment to issue.");
        if (next.Status != PurchaseOrderVersionStatus.Approved) throw Fail.Conflict("po.not_approved", "This amendment has not been approved yet.");
        next.CheckAgainst(Current, progress);
        var delta = next.Total - Current.Total;
        Current.MarkSuperseded();
        next.MarkCurrent(now);
        CurrentVersionNo = next.VersionNo;
        OutstandingCommitment += delta;
        AcknowledgedAt = null;
        IssuedAt = now;
        RefreshReceiptStatus(progress, now);
        return delta;
    }

    public void RefreshReceiptStatus(IReadOnlyCollection<LineProgress> progress, DateTimeOffset now)
    {
        var accepted = progress.Sum(p => p.Accepted);
        var complete = Current.Lines.All(l => progress.Where(p => p.LineNo == l.LineNo).Sum(p => p.Accepted) >= l.Quantity);
        var status = complete ? PurchaseOrderStatus.Received
            : accepted > 0 ? PurchaseOrderStatus.PartiallyReceived
            : AcknowledgedAt is null ? PurchaseOrderStatus.Issued : PurchaseOrderStatus.Acknowledged;
        MoveTo(status, null, now);
    }

    public void RecordPayment(decimal amount)
    {
        if (amount > OutstandingCommitment) throw Fail.Rule("po.commitment_exceeded", "Payment exceeds what this order still has committed.");
        OutstandingCommitment -= amount;
        PaidAmount += amount;
    }

    /// <summary>Closes the order and returns the residual commitment to release.</summary>
    public decimal Close(bool shortClose, string? reason, IReadOnlyCollection<LineProgress> progress, bool invoicesSettled, DateTimeOffset now)
    {
        if (Status is not (PurchaseOrderStatus.Received or PurchaseOrderStatus.PartiallyReceived)) throw Fail.Transition("purchase order", Status, "close");
        if (PendingAmendment is not null) throw Fail.Conflict("po.amendment_open", "Finish or reject the open amendment first.");
        var delivered = Status == PurchaseOrderStatus.Received;
        if (!delivered && !shortClose) throw Fail.Rule("po.not_fulfilled", "Not every line has been accepted. Use short close with a reason to end the order early.");
        if (!delivered) new Validator().Text(reason, "reason", "Short close reason", 1000, min: 5).ThrowIfInvalid();
        if (progress.Any(p => p.Invoiced < p.Accepted)) throw Fail.Rule("po.not_invoiced", "Some accepted goods have not been invoiced yet.");
        if (!invoicesSettled) throw Fail.Rule("po.invoices_open", "Every invoice must be paid or rejected before the order can close.");
        var residual = OutstandingCommitment;
        OutstandingCommitment = 0;
        IsShortClosed = !delivered;
        ClosedAt = now;
        MoveTo(PurchaseOrderStatus.Closed, reason?.Trim(), now);
        return residual;
    }

    /// <summary>Cancels an order nothing was accepted against and returns the commitment to release.</summary>
    public decimal Cancel(string reason, bool hasActivity, DateTimeOffset now)
    {
        if (Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Issued
            or PurchaseOrderStatus.Acknowledged or PurchaseOrderStatus.Declined))
            throw Fail.Transition("purchase order", Status, "cancel");
        if (hasActivity) throw Fail.Rule("po.has_activity", "Goods or invoices are recorded against this order. Short close it instead.");
        new Validator().Text(reason, "reason", "Reason", 1000, min: 5).ThrowIfInvalid();
        var release = OutstandingCommitment;
        OutstandingCommitment = 0;
        MoveTo(PurchaseOrderStatus.Cancelled, reason.Trim(), now);
        return release;
    }

    public PurchaseOrderVersion Version(int versionNo) =>
        _versions.FirstOrDefault(v => v.VersionNo == versionNo) ?? throw Fail.NotFound("Order version");

    private void MoveTo(PurchaseOrderStatus status, string? reason, DateTimeOffset now)
    {
        Status = status;
        StatusReason = reason;
        UpdatedAt = now;
    }
}

/// <summary>Supplier, pricing and delivery exactly as agreed for one version of an order.</summary>
public sealed class PurchaseOrderVersion : Entity
{
    private readonly List<PurchaseOrderLine> _lines = [];

    private PurchaseOrderVersion() { }

    internal static PurchaseOrderVersion FromQuote(Guid orderId, Rfq rfq, QuotationVersion quote, Supplier supplier,
        DeliveryDetails delivery, Guid userId, DateTimeOffset now)
    {
        var version = new PurchaseOrderVersion
        {
            PurchaseOrderId = orderId,
            VersionNo = 1,
            SupplierName = supplier.Name,
            SupplierRegistrationNo = supplier.RegistrationNo,
            SupplierContact = supplier.ContactName,
            SupplierEmail = supplier.Email,
            SupplierPhone = supplier.Phone,
            SupplierAddress = supplier.Address,
            PaymentTermDays = quote.PaymentTermDays,
            WarrantyMonths = quote.WarrantyMonths,
            ShippingAmount = quote.ShippingAmount,
            CreatedById = userId,
            CreatedAt = now
        };
        version.SetDelivery(delivery);
        foreach (var line in quote.Lines.OrderBy(l => l.LineNo))
        {
            var source = rfq.Lines.Single(l => l.Id == line.RfqLineId);
            version._lines.Add(new PurchaseOrderLine(version.Id, line.LineNo, source.Description, source.Specification,
                source.UnitId, line.Quantity, line.UnitPrice, line.TaxRate));
        }
        version.Recalculate();
        return version;
    }

    internal static PurchaseOrderVersion Amend(PurchaseOrderVersion source, int versionNo, string reason, DeliveryDetails delivery,
        decimal shippingAmount, IReadOnlyList<AmendedLine> lines, Guid userId, DateTimeOffset now)
    {
        if (lines.Count != source.Lines.Count || lines.Select(l => l.LineNo).Distinct().Count() != lines.Count
            || lines.Any(l => source.Lines.All(s => s.LineNo != l.LineNo)))
            throw Fail.Validation("lines", "An amendment must list every line of the current order once.");
        if (lines.Any(l => l.Quantity <= 0 || l.UnitPrice <= 0)) throw Fail.Validation("lines", "Quantities and prices must be greater than zero.");
        if (shippingAmount < 0) throw Fail.Validation("shippingAmount", "Shipping must be zero or more.");
        var version = new PurchaseOrderVersion
        {
            PurchaseOrderId = source.PurchaseOrderId,
            VersionNo = versionNo,
            ChangeReason = reason.Trim(),
            SupplierName = source.SupplierName,
            SupplierRegistrationNo = source.SupplierRegistrationNo,
            SupplierContact = source.SupplierContact,
            SupplierEmail = source.SupplierEmail,
            SupplierPhone = source.SupplierPhone,
            SupplierAddress = source.SupplierAddress,
            PaymentTermDays = source.PaymentTermDays,
            WarrantyMonths = source.WarrantyMonths,
            ShippingAmount = Money.Round(shippingAmount),
            CreatedById = userId,
            CreatedAt = now
        };
        version.SetDelivery(delivery);
        foreach (var old in source.Lines.OrderBy(l => l.LineNo))
        {
            var change = lines.Single(l => l.LineNo == old.LineNo);
            version._lines.Add(new PurchaseOrderLine(version.Id, old.LineNo, old.Description, old.Specification,
                old.UnitId, change.Quantity, change.UnitPrice, old.TaxRate));
        }
        version.Recalculate();
        return version;
    }

    public Guid PurchaseOrderId { get; private set; }
    public int VersionNo { get; private set; }
    public PurchaseOrderVersionStatus Status { get; private set; } = PurchaseOrderVersionStatus.Draft;
    public string? ChangeReason { get; private set; }
    public string SupplierName { get; private set; } = "";
    public string SupplierRegistrationNo { get; private set; } = "";
    public string SupplierContact { get; private set; } = "";
    public string SupplierEmail { get; private set; } = "";
    public string SupplierPhone { get; private set; } = "";
    public string SupplierAddress { get; private set; } = "";
    public string DeliveryAddress { get; private set; } = "";
    public DateOnly ExpectedDeliveryDate { get; private set; }
    public string Terms { get; private set; } = "";
    public int PaymentTermDays { get; private set; }
    public int WarrantyMonths { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal TaxTotal { get; private set; }
    public decimal ShippingAmount { get; private set; }
    public decimal Total { get; private set; }
    public Guid CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public DateTimeOffset? IssuedAt { get; private set; }
    public IReadOnlyCollection<PurchaseOrderLine> Lines => _lines;

    internal void SetDelivery(DeliveryDetails delivery)
    {
        new Validator()
            .Text(delivery.DeliveryAddress, "deliveryAddress", "Delivery address", 500)
            .Text(delivery.Terms, "terms", "Terms", 4000, required: false)
            .Check(delivery.ExpectedDeliveryDate != default, "expectedDeliveryDate", "Set the expected delivery date.")
            .ThrowIfInvalid();
        DeliveryAddress = delivery.DeliveryAddress.Trim();
        ExpectedDeliveryDate = delivery.ExpectedDeliveryDate;
        Terms = delivery.Terms.Trim();
    }

    internal void CheckAgainst(PurchaseOrderVersion current, IReadOnlyCollection<LineProgress> progress)
    {
        foreach (var line in _lines)
        {
            var done = progress.FirstOrDefault(p => p.LineNo == line.LineNo);
            if (done is null) continue;
            if (line.Quantity < done.Accepted)
                throw Fail.Validation("lines", $"Line {line.LineNo} cannot drop below the {done.Accepted:0.####} already accepted.");
            if (done.Invoiced > 0 && line.UnitPrice != current.Lines.Single(l => l.LineNo == line.LineNo).UnitPrice)
                throw Fail.Validation("lines", $"Line {line.LineNo} is already invoiced, so its price cannot change.");
        }
    }

    internal void MarkDraft() => Status = PurchaseOrderVersionStatus.Draft;
    internal void MarkPending() => Status = PurchaseOrderVersionStatus.PendingApproval;
    internal void MarkRejected() => Status = PurchaseOrderVersionStatus.Rejected;
    internal void MarkSuperseded() => Status = PurchaseOrderVersionStatus.Superseded;
    internal void MarkCurrent(DateTimeOffset now) => (Status, IssuedAt) = (PurchaseOrderVersionStatus.Current, now);

    internal void MarkApproved(DateTimeOffset now)
    {
        if (Status != PurchaseOrderVersionStatus.PendingApproval) throw Fail.Transition("order version", Status, "approve");
        (Status, ApprovedAt) = (PurchaseOrderVersionStatus.Approved, now);
    }

    private void Recalculate()
    {
        Subtotal = _lines.Sum(l => l.NetAmount);
        TaxTotal = _lines.Sum(l => l.TaxAmount);
        Total = Subtotal + TaxTotal + ShippingAmount;
    }
}

public sealed class PurchaseOrderLine : Entity
{
    private PurchaseOrderLine() { }

    internal PurchaseOrderLine(Guid versionId, int lineNo, string description, string? specification, Guid unitId,
        decimal quantity, decimal unitPrice, decimal taxRate)
    {
        PurchaseOrderVersionId = versionId;
        LineNo = lineNo;
        Description = description;
        Specification = specification;
        UnitId = unitId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        TaxRate = taxRate;
        NetAmount = Money.LineNet(quantity, unitPrice);
        TaxAmount = Money.Tax(NetAmount, taxRate);
    }

    public Guid PurchaseOrderVersionId { get; private set; }

    /// <summary>Stable across versions, so receipts and invoices refer to it.</summary>
    public int LineNo { get; private set; }
    public string Description { get; private set; } = "";
    public string? Specification { get; private set; }
    public Guid UnitId { get; private set; }
    public Unit? Unit { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal NetAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
}
