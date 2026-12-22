using System.Text;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Purchasing;

namespace ProcureFlow.Domain.Invoicing;

public enum InvoiceStatus
{
    Draft, Submitted, Matching, Matched, Exception, CorrectionRequired,
    PendingPaymentApproval, ApprovedForPayment, PartiallyPaid, Paid, Rejected
}

public sealed record InvoiceLineInput(int LineNo, decimal Quantity, decimal UnitPrice, decimal TaxRate);

public sealed class Invoice : Aggregate
{
    /// <summary>Statuses whose quantities count against what may still be billed.</summary>
    public static readonly InvoiceStatus[] HoldingStatuses =
    [
        InvoiceStatus.Matched, InvoiceStatus.PendingPaymentApproval, InvoiceStatus.ApprovedForPayment,
        InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid
    ];

    private readonly List<InvoiceLine> _lines = [];
    private readonly List<InvoiceMatchResult> _matchResults = [];

    private Invoice() { }

    public Invoice(string reference, PurchaseOrder order, string supplierInvoiceNo, DateOnly invoiceDate, decimal shippingAmount, decimal roundingAdjustment,
        IReadOnlyList<InvoiceLineInput> lines, Guid userId, DateTimeOffset now)
    {
        Reference = reference;
        PurchaseOrderId = order.Id;
        SupplierId = order.SupplierId;
        CreatedById = userId;
        CreatedAt = now;
        Apply(order, supplierInvoiceNo, invoiceDate, shippingAmount, roundingAdjustment, lines, now);
    }

    public string Reference { get; private set; } = "";
    public string SupplierInvoiceNo { get; private set; } = "";
    public string NormalizedInvoiceNo { get; private set; } = "";
    public DateOnly InvoiceDate { get; private set; }
    public Guid PurchaseOrderId { get; private set; }
    public PurchaseOrder? PurchaseOrder { get; private set; }
    public Guid SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }
    public InvoiceStatus Status { get; private set; } = InvoiceStatus.Draft;
    public string? StatusReason { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal TaxTotal { get; private set; }
    public decimal ShippingAmount { get; private set; }

    /// <summary>Zero or negative. Absorbs the sen that partial billing can round up past the order total.</summary>
    public decimal RoundingAdjustment { get; private set; }
    public decimal Total { get; private set; }
    public decimal PaidAmount { get; private set; }
    public decimal OutstandingAmount => Total - PaidAmount;
    public int MatchRunNo { get; private set; }

    /// <summary>Set when finance accepted a variance, with the reason kept for audit.</summary>
    public string? VarianceAcceptedReason { get; private set; }
    public Guid? VarianceAcceptedById { get; private set; }
    public Guid? PaymentApprovedById { get; private set; }
    public DateTimeOffset? PaymentApprovedAt { get; private set; }
    public Guid CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public IReadOnlyCollection<InvoiceLine> Lines => _lines;
    public IReadOnlyCollection<InvoiceMatchResult> MatchResults => _matchResults;

    public bool IsEditable => Status is InvoiceStatus.Draft or InvoiceStatus.CorrectionRequired;

    /// <summary>Drops case, spaces and punctuation so "INV-001" and "inv 001" collide.</summary>
    public static string Normalize(string invoiceNo)
    {
        var builder = new StringBuilder(invoiceNo.Length);
        foreach (var c in invoiceNo.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)) builder.Append(char.ToUpperInvariant(c));
        return builder.ToString();
    }

    public void Update(PurchaseOrder order, string supplierInvoiceNo, DateOnly invoiceDate, decimal shippingAmount, decimal roundingAdjustment,
        IReadOnlyList<InvoiceLineInput> lines, DateTimeOffset now)
    {
        if (!IsEditable) throw Fail.Transition("invoice", Status, "edit");
        Apply(order, supplierInvoiceNo, invoiceDate, shippingAmount, roundingAdjustment, lines, now);
    }

    public void Submit(DateTimeOffset now)
    {
        if (!IsEditable) throw Fail.Transition("invoice", Status, "submit");
        SubmittedAt = now;
        MoveTo(InvoiceStatus.Submitted, null, now);
    }

    /// <summary>Compares this invoice with the order and accepted receipts, with zero tolerance.</summary>
    public bool Match(PurchaseOrder order, IReadOnlyCollection<LineProgress> progress, decimal otherInvoicedTotal, decimal otherShipping, DateTimeOffset now)
    {
        if (Status is not (InvoiceStatus.Submitted or InvoiceStatus.Exception)) throw Fail.Transition("invoice", Status, "match");
        MoveTo(InvoiceStatus.Matching, null, now);
        MatchRunNo++;
        var results = ThreeWayMatch.Run(this, order, progress, otherInvoicedTotal, otherShipping, now);
        _matchResults.AddRange(results);
        var failures = results.Where(r => !r.Passed).ToList();
        if (failures.Count == 0) MoveTo(InvoiceStatus.Matched, null, now);
        else MoveTo(InvoiceStatus.Exception, string.Join(" ", failures.Select(f => f.Message)), now);
        return failures.Count == 0;
    }

    public void AcceptVariance(string reason, Guid userId, DateTimeOffset now)
    {
        if (Status != InvoiceStatus.Exception) throw Fail.Transition("invoice", Status, "accept the variance on");
        new Validator().Text(reason, "reason", "Review reason", 1000, min: 10).ThrowIfInvalid();
        var blocking = _matchResults.Where(r => r.RunNo == MatchRunNo && !r.Passed && !r.CanBeAccepted).ToList();
        if (blocking.Count > 0)
            throw Fail.Rule("invoice.variance_blocked",
                $"This exception cannot be accepted: {string.Join(" ", blocking.Select(b => b.Message))} Ask the supplier for a correction.");
        VarianceAcceptedReason = reason.Trim();
        VarianceAcceptedById = userId;
        MoveTo(InvoiceStatus.Matched, null, now);
    }

    public void RequestCorrection(string reason, DateTimeOffset now)
    {
        if (Status != InvoiceStatus.Exception) throw Fail.Transition("invoice", Status, "return");
        new Validator().Text(reason, "reason", "Reason", 1000, min: 5).ThrowIfInvalid();
        ClearReview();
        MoveTo(InvoiceStatus.CorrectionRequired, reason.Trim(), now);
    }

    public void Reject(string reason, DateTimeOffset now)
    {
        if (Status is not (InvoiceStatus.Exception or InvoiceStatus.CorrectionRequired)) throw Fail.Transition("invoice", Status, "reject");
        new Validator().Text(reason, "reason", "Reason", 1000, min: 5).ThrowIfInvalid();
        MoveTo(InvoiceStatus.Rejected, reason.Trim(), now);
    }

    public void RequestPaymentApproval(DateTimeOffset now)
    {
        if (Status != InvoiceStatus.Matched) throw Fail.Transition("invoice", Status, "send for payment approval");
        MoveTo(InvoiceStatus.PendingPaymentApproval, null, now);
    }

    public void ApprovePayment(Guid userId, DateTimeOffset now)
    {
        if (Status != InvoiceStatus.PendingPaymentApproval) throw Fail.Transition("invoice", Status, "approve payment for");
        PaymentApprovedById = userId;
        PaymentApprovedAt = now;
        MoveTo(InvoiceStatus.ApprovedForPayment, null, now);
    }

    public void RefusePayment(string reason, DateTimeOffset now)
    {
        if (Status != InvoiceStatus.PendingPaymentApproval) throw Fail.Transition("invoice", Status, "refuse payment for");
        ClearReview();
        MoveTo(InvoiceStatus.Exception, reason, now);
    }

    public Payment RecordPayment(string reference, decimal amount, DateOnly paidOn, string method, string externalReference, string? notes,
        Guid userId, DateTimeOffset now)
    {
        if (Status is not (InvoiceStatus.ApprovedForPayment or InvoiceStatus.PartiallyPaid)) throw Fail.Transition("invoice", Status, "pay");
        if (userId == PaymentApprovedById)
            throw Fail.Forbidden("The person who approved this payment cannot also record it.", "payment.separation_of_duties");
        new Validator()
            .Check(amount > 0 && amount == Money.Round(amount), "amount", "Enter an amount above zero with at most two decimals.")
            .Check(paidOn <= DateOnly.FromDateTime(now.UtcDateTime.AddDays(1)), "paidOn", "The payment date cannot be in the future.")
            .Text(externalReference, "externalReference", "Payment reference", 100)
            .Text(method, "method", "Method", 50)
            .Text(notes, "notes", "Notes", 1000, required: false)
            .ThrowIfInvalid();
        if (amount > OutstandingAmount)
            throw Fail.Rule("payment.exceeds_outstanding", $"Only {Money.Format(OutstandingAmount)} is still unpaid on this invoice.");
        PaidAmount += amount;
        MoveTo(OutstandingAmount == 0 ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid, null, now);
        return new Payment(reference, Id, amount, paidOn, method.Trim(), externalReference.Trim(), notes?.Trim(), userId, now);
    }

    private void ClearReview() => (VarianceAcceptedReason, VarianceAcceptedById) = (null, null);

    private void MoveTo(InvoiceStatus status, string? reason, DateTimeOffset now)
    {
        Status = status;
        StatusReason = reason;
        UpdatedAt = now;
    }

    private void Apply(PurchaseOrder order, string supplierInvoiceNo, DateOnly invoiceDate, decimal shippingAmount, decimal roundingAdjustment,
        IReadOnlyList<InvoiceLineInput> lines, DateTimeOffset now)
    {
        if (!order.CanInvoice)
            throw Fail.Conflict("invoice.order_not_invoiceable", "Invoices open once goods have been accepted against the order.");
        var check = new Validator()
            .Text(supplierInvoiceNo, "supplierInvoiceNo", "Invoice number", 60)
            .Check(Normalize(supplierInvoiceNo ?? "").Length > 0, "supplierInvoiceNo", "Invoice number needs letters or digits.")
            .Check(invoiceDate <= DateOnly.FromDateTime(now.UtcDateTime.AddDays(1)), "invoiceDate", "The invoice date cannot be in the future.")
            .Check(shippingAmount >= 0, "shippingAmount", "Shipping must be zero or more.")
            .Check(roundingAdjustment is > -1 and <= 0, "roundingAdjustment", "Rounding can only reduce the total, by less than RM 1.")
            .Check(lines.Any(l => l.Quantity > 0), "lines", "Bill at least one line.")
            .Check(lines.Select(l => l.LineNo).Distinct().Count() == lines.Count, "lines", "Each order line can appear only once.");
        foreach (var line in lines)
        {
            check.Check(order.Current.Lines.Any(l => l.LineNo == line.LineNo), "lines", $"Line {line.LineNo} is not on this order.")
                .Check(line.Quantity >= 0, "lines", $"Line {line.LineNo}: quantity cannot be negative.")
                .Check(line.UnitPrice is >= 0 and <= 100_000_000, "lines", $"Line {line.LineNo}: enter a valid unit price.")
                .Check(line.TaxRate is >= 0 and <= 100, "lines", $"Line {line.LineNo}: tax must be between 0 and 100 percent.");
        }
        check.ThrowIfInvalid();

        SupplierInvoiceNo = supplierInvoiceNo!.Trim();
        NormalizedInvoiceNo = Normalize(supplierInvoiceNo);
        InvoiceDate = invoiceDate;
        ShippingAmount = Money.Round(shippingAmount);
        RoundingAdjustment = Money.Round(roundingAdjustment);
        _lines.Clear();
        _lines.AddRange(lines.Where(l => l.Quantity > 0).OrderBy(l => l.LineNo).Select(l => new InvoiceLine(Id, l)));
        Subtotal = _lines.Sum(l => l.NetAmount);
        TaxTotal = _lines.Sum(l => l.TaxAmount);
        Total = Subtotal + TaxTotal + ShippingAmount + RoundingAdjustment;
        UpdatedAt = now;
    }
}

public sealed class InvoiceLine : Entity
{
    private InvoiceLine() { }

    internal InvoiceLine(Guid invoiceId, InvoiceLineInput input)
    {
        InvoiceId = invoiceId;
        LineNo = input.LineNo;
        Quantity = input.Quantity;
        UnitPrice = input.UnitPrice;
        TaxRate = input.TaxRate;
        NetAmount = Money.LineNet(Quantity, UnitPrice);
        TaxAmount = Money.Tax(NetAmount, TaxRate);
    }

    public Guid InvoiceId { get; private set; }
    public int LineNo { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal NetAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
}

public enum MatchCheck { Quantity, UnitPrice, TaxRate, Shipping, Commitment }

public sealed class InvoiceMatchResult : Entity, IAppendOnly
{
    private InvoiceMatchResult() { }

    internal InvoiceMatchResult(Guid invoiceId, int runNo, int? lineNo, MatchCheck check, decimal expected, decimal actual,
        bool passed, bool canBeAccepted, string message, DateTimeOffset now)
    {
        InvoiceId = invoiceId;
        RunNo = runNo;
        LineNo = lineNo;
        Check = check;
        Expected = expected;
        Actual = actual;
        Passed = passed;
        CanBeAccepted = canBeAccepted;
        Message = message;
        CreatedAt = now;
    }

    public Guid InvoiceId { get; private set; }
    public int RunNo { get; private set; }
    public int? LineNo { get; private set; }
    public MatchCheck Check { get; private set; }
    public decimal Expected { get; private set; }
    public decimal Actual { get; private set; }
    public bool Passed { get; private set; }

    /// <summary>False for billing goods that were not accepted or exceeding the commitment, which review can never waive.</summary>
    public bool CanBeAccepted { get; private set; }
    public string Message { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
}

public static class ThreeWayMatch
{
    public static List<InvoiceMatchResult> Run(Invoice invoice, PurchaseOrder order, IReadOnlyCollection<LineProgress> progress,
        decimal otherInvoicedTotal, decimal otherShipping, DateTimeOffset now)
    {
        var results = new List<InvoiceMatchResult>();
        foreach (var line in invoice.Lines.OrderBy(l => l.LineNo))
        {
            var ordered = order.Current.Lines.Single(l => l.LineNo == line.LineNo);
            var done = progress.FirstOrDefault(p => p.LineNo == line.LineNo) ?? new LineProgress(line.LineNo, 0, 0, 0);
            var billable = done.Accepted - done.Invoiced;
            Add(line.LineNo, MatchCheck.Quantity, billable, line.Quantity, line.Quantity <= billable, false,
                $"Line {line.LineNo} bills {line.Quantity:0.####} but only {billable:0.####} accepted and unbilled.");
            Add(line.LineNo, MatchCheck.UnitPrice, ordered.UnitPrice, line.UnitPrice, line.UnitPrice == ordered.UnitPrice, true,
                $"Line {line.LineNo} is priced at {Money.Format(line.UnitPrice)}, the order says {Money.Format(ordered.UnitPrice)}.");
            Add(line.LineNo, MatchCheck.TaxRate, ordered.TaxRate, line.TaxRate, line.TaxRate == ordered.TaxRate, true,
                $"Line {line.LineNo} is taxed at {line.TaxRate:0.##}%, the order says {ordered.TaxRate:0.##}%.");
        }
        var shippingLeft = order.Current.ShippingAmount - otherShipping;
        Add(null, MatchCheck.Shipping, shippingLeft, invoice.ShippingAmount, invoice.ShippingAmount <= shippingLeft, true,
            $"Shipping of {Money.Format(invoice.ShippingAmount)} exceeds the {Money.Format(shippingLeft)} left on the order.");
        var commitmentLeft = order.Current.Total - otherInvoicedTotal;
        Add(null, MatchCheck.Commitment, commitmentLeft, invoice.Total, invoice.Total <= commitmentLeft, false,
            $"The invoice total {Money.Format(invoice.Total)} exceeds the {Money.Format(commitmentLeft)} still committed.");
        return results;

        void Add(int? lineNo, MatchCheck check, decimal expected, decimal actual, bool passed, bool canAccept, string failure) =>
            results.Add(new InvoiceMatchResult(invoice.Id, invoice.MatchRunNo, lineNo, check, expected, actual, passed, canAccept,
                passed ? "Matches" : failure, now));
    }
}

public sealed class Payment : Entity, IAppendOnly
{
    private Payment() { }

    internal Payment(string reference, Guid invoiceId, decimal amount, DateOnly paidOn, string method, string externalReference,
        string? notes, Guid userId, DateTimeOffset now)
    {
        Reference = reference;
        InvoiceId = invoiceId;
        Amount = amount;
        PaidOn = paidOn;
        Method = method;
        ExternalReference = externalReference;
        Notes = notes;
        RecordedById = userId;
        RecordedAt = now;
    }

    public string Reference { get; private set; } = "";
    public Guid InvoiceId { get; private set; }
    public Invoice? Invoice { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly PaidOn { get; private set; }
    public string Method { get; private set; } = "";
    public string ExternalReference { get; private set; } = "";
    public string? Notes { get; private set; }
    public Guid RecordedById { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
}
