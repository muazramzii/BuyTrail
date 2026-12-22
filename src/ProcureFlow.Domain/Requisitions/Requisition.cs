using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;

namespace ProcureFlow.Domain.Requisitions;

public enum RequisitionStatus { Draft, PendingManager, PendingFinance, Approved, RevisionRequired, Rejected, Cancelled }

public sealed record RequisitionHeader(
    string Title, Guid DepartmentId, Guid CostCentreId, Guid CategoryId, DateOnly RequiredDate, string Justification);

public sealed record RequisitionLineInput(
    string Description, string? Specification, decimal Quantity, Guid UnitId, decimal UnitPrice, decimal TaxRate);

public sealed class Requisition : Aggregate
{
    private readonly List<RequisitionLine> _lines = [];
    private readonly List<RequisitionSnapshot> _snapshots = [];

    private Requisition() { }

    public Requisition(string reference, Guid requesterId, RequisitionHeader header, IReadOnlyList<RequisitionLineInput> lines, DateTimeOffset now)
    {
        Reference = reference;
        RequesterId = requesterId;
        CreatedAt = now;
        Apply(header, lines, now);
    }

    public string Reference { get; private set; } = "";
    public Guid RequesterId { get; private set; }
    public string Title { get; private set; } = "";
    public Guid DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public Guid CostCentreId { get; private set; }
    public CostCentre? CostCentre { get; private set; }
    public Guid CategoryId { get; private set; }
    public Category? Category { get; private set; }
    public DateOnly RequiredDate { get; private set; }
    public string Justification { get; private set; } = "";
    public RequisitionStatus Status { get; private set; } = RequisitionStatus.Draft;
    public decimal Subtotal { get; private set; }
    public decimal TaxTotal { get; private set; }
    public decimal Total { get; private set; }
    public int RevisionNo { get; private set; }
    public Guid? BudgetAllocationId { get; private set; }
    public BudgetAllocation? BudgetAllocation { get; private set; }

    /// <summary>Reservation still held for this request. Zero once an order commits it or it is released.</summary>
    public decimal ReservedAmount { get; private set; }
    public string? StatusReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public IReadOnlyCollection<RequisitionLine> Lines => _lines;
    public IReadOnlyCollection<RequisitionSnapshot> Snapshots => _snapshots;

    public bool IsEditable => Status is RequisitionStatus.Draft or RequisitionStatus.RevisionRequired;

    public void Update(RequisitionHeader header, IReadOnlyList<RequisitionLineInput> lines, DateTimeOffset now)
    {
        if (!IsEditable) throw Fail.Transition("requisition", Status, "edit");
        Apply(header, lines, now);
    }

    public void Submit(Guid budgetAllocationId, string snapshotJson, DateTimeOffset now)
    {
        if (!IsEditable) throw Fail.Transition("requisition", Status, "submit");
        if (_lines.Count == 0) throw Fail.Validation("lines", "Add at least one line before submitting.");
        if (Total <= 0) throw Fail.Validation("lines", "The request total must be greater than zero.");
        RevisionNo++;
        BudgetAllocationId = budgetAllocationId;
        _snapshots.Add(new RequisitionSnapshot(Id, RevisionNo, snapshotJson, Total, now));
        SubmittedAt = now;
        MoveTo(RequisitionStatus.PendingManager, null, now);
    }

    public void ForwardToFinance(DateTimeOffset now)
    {
        if (Status != RequisitionStatus.PendingManager) throw Fail.Transition("requisition", Status, "forward");
        MoveTo(RequisitionStatus.PendingFinance, null, now);
    }

    public void Approve(DateTimeOffset now)
    {
        if (Status != RequisitionStatus.PendingFinance) throw Fail.Transition("requisition", Status, "approve");
        ReservedAmount = Total;
        ApprovedAt = now;
        MoveTo(RequisitionStatus.Approved, null, now);
    }

    public void Return(string reason, DateTimeOffset now)
    {
        RequirePending("return");
        MoveTo(RequisitionStatus.RevisionRequired, reason, now);
    }

    public void Reject(string reason, DateTimeOffset now)
    {
        RequirePending("reject");
        MoveTo(RequisitionStatus.Rejected, reason, now);
    }

    public void Cancel(string reason, DateTimeOffset now)
    {
        if (Status is RequisitionStatus.Cancelled or RequisitionStatus.Rejected)
            throw Fail.Transition("requisition", Status, "cancel");
        ReservedAmount = 0;
        MoveTo(RequisitionStatus.Cancelled, reason, now);
    }

    public void IncreaseReservation(decimal amount) => ReservedAmount += amount;
    public void ConsumeReservation() => ReservedAmount = 0;
    public void RestoreReservation(decimal amount) => ReservedAmount = amount;

    private void RequirePending(string action)
    {
        if (Status is not (RequisitionStatus.PendingManager or RequisitionStatus.PendingFinance))
            throw Fail.Transition("requisition", Status, action);
    }

    private void MoveTo(RequisitionStatus status, string? reason, DateTimeOffset now)
    {
        Status = status;
        StatusReason = reason;
        UpdatedAt = now;
    }

    private void Apply(RequisitionHeader header, IReadOnlyList<RequisitionLineInput> lines, DateTimeOffset now)
    {
        var check = new Validator()
            .Text(header.Title, "title", "Title", 200)
            .Text(header.Justification, "justification", "Justification", 2000)
            .Check(lines.Count <= 200, "lines", "A request can hold up to 200 lines.");
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            check.Text(line.Description, $"lines[{i}].description", "Item", 300)
                .Text(line.Specification, $"lines[{i}].specification", "Specification", 1000, required: false)
                .Check(line.Quantity is > 0 and <= 1_000_000, $"lines[{i}].quantity", "Quantity must be between 0 and 1,000,000.")
                .Check(line.UnitPrice is >= 0 and <= 100_000_000, $"lines[{i}].unitPrice", "Unit price must be zero or more.")
                .Check(line.TaxRate is >= 0 and <= 100, $"lines[{i}].taxRate", "Tax must be between 0 and 100 percent.");
        }
        check.ThrowIfInvalid();

        Title = header.Title.Trim();
        DepartmentId = header.DepartmentId;
        CostCentreId = header.CostCentreId;
        CategoryId = header.CategoryId;
        RequiredDate = header.RequiredDate;
        Justification = header.Justification.Trim();
        _lines.Clear();
        _lines.AddRange(lines.Select((l, i) => new RequisitionLine(Id, i + 1, l)));
        Subtotal = _lines.Sum(l => l.NetAmount);
        TaxTotal = _lines.Sum(l => l.TaxAmount);
        Total = Subtotal + TaxTotal;
        UpdatedAt = now;
    }
}

public sealed class RequisitionLine : Entity
{
    private RequisitionLine() { }

    internal RequisitionLine(Guid requisitionId, int lineNo, RequisitionLineInput input)
    {
        RequisitionId = requisitionId;
        LineNo = lineNo;
        Description = input.Description.Trim();
        Specification = string.IsNullOrWhiteSpace(input.Specification) ? null : input.Specification.Trim();
        Quantity = input.Quantity;
        UnitId = input.UnitId;
        UnitPrice = input.UnitPrice;
        TaxRate = input.TaxRate;
        NetAmount = Money.LineNet(Quantity, UnitPrice);
        TaxAmount = Money.Tax(NetAmount, TaxRate);
    }

    public Guid RequisitionId { get; private set; }
    public int LineNo { get; private set; }
    public string Description { get; private set; } = "";
    public string? Specification { get; private set; }
    public decimal Quantity { get; private set; }
    public Guid UnitId { get; private set; }
    public Unit? Unit { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal NetAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
}

/// <summary>The request exactly as it was submitted for one approval round.</summary>
public sealed class RequisitionSnapshot : Entity, IAppendOnly
{
    private RequisitionSnapshot() { }

    internal RequisitionSnapshot(Guid requisitionId, int revisionNo, string json, decimal total, DateTimeOffset at)
    {
        RequisitionId = requisitionId;
        RevisionNo = revisionNo;
        Json = json;
        Total = total;
        SubmittedAt = at;
    }

    public Guid RequisitionId { get; private set; }
    public int RevisionNo { get; private set; }
    public string Json { get; private set; } = "";
    public decimal Total { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
}
