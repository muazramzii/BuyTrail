using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Purchasing;

namespace ProcureFlow.Domain.Receiving;

public enum GoodsReceiptStatus { Draft, Posted, Reversed }

public sealed record GoodsReceiptLineInput(int LineNo, decimal AcceptedQuantity, decimal RejectedQuantity, string? RejectionReason);

public sealed class GoodsReceipt : Aggregate
{
    private readonly List<GoodsReceiptLine> _lines = [];

    private GoodsReceipt() { }

    public GoodsReceipt(string reference, PurchaseOrder order, DateOnly receivedDate, string? deliveryNoteNo, string? notes,
        IReadOnlyList<GoodsReceiptLineInput> lines, Guid userId, DateTimeOffset now)
    {
        Reference = reference;
        PurchaseOrderId = order.Id;
        CreatedById = userId;
        CreatedAt = now;
        Apply(order, receivedDate, deliveryNoteNo, notes, lines, now);
    }

    public string Reference { get; private set; } = "";
    public Guid PurchaseOrderId { get; private set; }
    public PurchaseOrder? PurchaseOrder { get; private set; }
    public GoodsReceiptStatus Status { get; private set; } = GoodsReceiptStatus.Draft;
    public DateOnly ReceivedDate { get; private set; }
    public string? DeliveryNoteNo { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? PostedById { get; private set; }
    public DateTimeOffset? PostedAt { get; private set; }
    public Guid? ReversedById { get; private set; }
    public DateTimeOffset? ReversedAt { get; private set; }
    public string? ReversalReason { get; private set; }
    public IReadOnlyCollection<GoodsReceiptLine> Lines => _lines;

    public void Update(PurchaseOrder order, DateOnly receivedDate, string? deliveryNoteNo, string? notes,
        IReadOnlyList<GoodsReceiptLineInput> lines, DateTimeOffset now)
    {
        if (Status != GoodsReceiptStatus.Draft) throw Fail.Transition("goods receipt", Status, "edit");
        Apply(order, receivedDate, deliveryNoteNo, notes, lines, now);
    }

    /// <summary>Posts against quantities read under the order lock, so two receipts cannot both fill the same gap.</summary>
    public void Post(PurchaseOrder order, IReadOnlyCollection<LineProgress> progress, Guid userId, DateTimeOffset now)
    {
        if (Status != GoodsReceiptStatus.Draft) throw Fail.Transition("goods receipt", Status, "post");
        RequireReceivable(order);
        foreach (var line in _lines)
        {
            var ordered = order.Current.Lines.FirstOrDefault(l => l.LineNo == line.LineNo) ?? throw Fail.NotFound($"Order line {line.LineNo}");
            var accepted = progress.Where(p => p.LineNo == line.LineNo).Sum(p => p.Accepted);
            var remaining = ordered.Quantity - accepted;
            if (line.AcceptedQuantity > remaining)
                throw Fail.Rule("receipt.over_receipt",
                    $"Line {line.LineNo}: accepting {line.AcceptedQuantity:0.####} exceeds the {remaining:0.####} still outstanding.");
        }
        Status = GoodsReceiptStatus.Posted;
        PostedById = userId;
        PostedAt = now;
    }

    public void Reverse(string reason, IReadOnlyCollection<LineProgress> progress, Guid userId, DateTimeOffset now)
    {
        if (Status != GoodsReceiptStatus.Posted) throw Fail.Transition("goods receipt", Status, "reverse");
        new Validator().Text(reason, "reason", "Reversal reason", 1000, min: 5).ThrowIfInvalid();
        foreach (var line in _lines)
        {
            var done = progress.First(p => p.LineNo == line.LineNo);
            if (done.Accepted - line.AcceptedQuantity < done.Invoiced)
                throw Fail.Rule("receipt.already_invoiced",
                    $"Line {line.LineNo} has already been invoiced. Reject or correct the invoice before reversing this receipt.");
        }
        Status = GoodsReceiptStatus.Reversed;
        ReversalReason = reason.Trim();
        ReversedById = userId;
        ReversedAt = now;
    }

    private static void RequireReceivable(PurchaseOrder order)
    {
        if (!order.IsWithSupplier)
            throw Fail.Conflict("receipt.order_not_receivable", $"Goods cannot be received against an order in status {order.Status}.");
    }

    private void Apply(PurchaseOrder order, DateOnly receivedDate, string? deliveryNoteNo, string? notes,
        IReadOnlyList<GoodsReceiptLineInput> lines, DateTimeOffset now)
    {
        RequireReceivable(order);
        var check = new Validator()
            .Text(deliveryNoteNo, "deliveryNoteNo", "Delivery note number", 100, required: false)
            .Text(notes, "notes", "Notes", 2000, required: false)
            .Check(receivedDate <= DateOnly.FromDateTime(now.UtcDateTime.AddDays(1)), "receivedDate", "The received date cannot be in the future.")
            .Check(lines.Any(l => l.AcceptedQuantity > 0 || l.RejectedQuantity > 0), "lines", "Record a quantity on at least one line.")
            .Check(lines.Select(l => l.LineNo).Distinct().Count() == lines.Count, "lines", "Each order line can appear only once.");
        foreach (var line in lines)
        {
            check.Check(order.Current.Lines.Any(l => l.LineNo == line.LineNo), "lines", $"Line {line.LineNo} is not on this order.")
                .Check(line.AcceptedQuantity >= 0 && line.RejectedQuantity >= 0, "lines", $"Line {line.LineNo}: quantities cannot be negative.")
                .Check(line.RejectedQuantity <= 0 || !string.IsNullOrWhiteSpace(line.RejectionReason), "lines", $"Line {line.LineNo}: say why goods were rejected.")
                .Text(line.RejectionReason, "lines", "Rejection reason", 500, required: false);
        }
        check.ThrowIfInvalid();
        ReceivedDate = receivedDate;
        DeliveryNoteNo = deliveryNoteNo?.Trim();
        Notes = notes?.Trim();
        _lines.Clear();
        _lines.AddRange(lines.Where(l => l.AcceptedQuantity > 0 || l.RejectedQuantity > 0).OrderBy(l => l.LineNo).Select(l => new GoodsReceiptLine(Id, l)));
    }
}

public sealed class GoodsReceiptLine : Entity
{
    private GoodsReceiptLine() { }

    internal GoodsReceiptLine(Guid receiptId, GoodsReceiptLineInput input)
    {
        GoodsReceiptId = receiptId;
        LineNo = input.LineNo;
        AcceptedQuantity = input.AcceptedQuantity;
        RejectedQuantity = input.RejectedQuantity;
        RejectionReason = string.IsNullOrWhiteSpace(input.RejectionReason) ? null : input.RejectionReason.Trim();
    }

    public Guid GoodsReceiptId { get; private set; }
    public int LineNo { get; private set; }
    public decimal AcceptedQuantity { get; private set; }
    public decimal RejectedQuantity { get; private set; }
    public string? RejectionReason { get; private set; }
}
