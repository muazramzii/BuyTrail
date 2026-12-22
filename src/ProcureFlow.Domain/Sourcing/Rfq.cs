using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Requisitions;

namespace ProcureFlow.Domain.Sourcing;

public enum RfqStatus { Draft, Open, Closed, Evaluated, Awarded, Cancelled }
public enum InvitationStatus { Pending, Invited, Quoted, Declined }

public sealed record ScoringWeights(int Price, int Delivery, int Warranty, int PaymentTerms)
{
    public static readonly ScoringWeights Default = new(60, 20, 10, 10);
}

public sealed class Rfq : Aggregate
{
    private readonly List<RfqLine> _lines = [];
    private readonly List<RfqInvitation> _invitations = [];
    private readonly List<QuotationScore> _scores = [];

    private Rfq() { }

    public Rfq(string reference, Requisition requisition, Guid createdById, DateTimeOffset now)
    {
        if (requisition.Status != RequisitionStatus.Approved) throw Fail.Transition("requisition", requisition.Status, "source");
        if (requisition.ReservedAmount <= 0) throw Fail.Rule("rfq.no_reservation", "This request no longer holds a budget reservation.");
        Reference = reference;
        RequisitionId = requisition.Id;
        DepartmentId = requisition.DepartmentId;
        CategoryId = requisition.CategoryId;
        Title = requisition.Title;
        CreatedById = createdById;
        CreatedAt = UpdatedAt = now;
        _lines.AddRange(requisition.Lines.OrderBy(l => l.LineNo).Select(l => new RfqLine(Id, l)));
    }

    public string Reference { get; private set; } = "";
    public Guid RequisitionId { get; private set; }
    public Requisition? Requisition { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public Guid CategoryId { get; private set; }
    public Category? Category { get; private set; }
    public string Title { get; private set; } = "";
    public string Terms { get; private set; } = "";
    public DateTimeOffset? Deadline { get; private set; }
    public RfqStatus Status { get; private set; } = RfqStatus.Draft;
    public int PriceWeight { get; private set; } = ScoringWeights.Default.Price;
    public int DeliveryWeight { get; private set; } = ScoringWeights.Default.Delivery;
    public int WarrantyWeight { get; private set; } = ScoringWeights.Default.Warranty;
    public int PaymentTermsWeight { get; private set; } = ScoringWeights.Default.PaymentTerms;
    public Guid CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? StatusReason { get; private set; }
    public IReadOnlyCollection<RfqLine> Lines => _lines;
    public IReadOnlyCollection<RfqInvitation> Invitations => _invitations;
    public IReadOnlyCollection<QuotationScore> Scores => _scores;
    public ScoringWeights Weights => new(PriceWeight, DeliveryWeight, WarrantyWeight, PaymentTermsWeight);

    public void Update(string title, string terms, DateTimeOffset? deadline, ScoringWeights weights,
        IReadOnlyCollection<Supplier> suppliers, DateTimeOffset now)
    {
        if (Status != RfqStatus.Draft) throw Fail.Transition("RFQ", Status, "edit");
        var check = new Validator().Text(title, "title", "Title", 200).Text(terms, "terms", "Terms", 4000, required: false);
        CheckWeights(check, weights);
        foreach (var supplier in suppliers)
        {
            check.Check(supplier.Status == SupplierStatus.Active, "supplierIds", $"{supplier.Name} is suspended.")
                .Check(supplier.Supplies(CategoryId), "supplierIds", $"{supplier.Name} is not approved for this category.");
        }
        check.ThrowIfInvalid();

        Title = title.Trim();
        Terms = terms.Trim();
        Deadline = deadline?.ToUniversalTime();
        (PriceWeight, DeliveryWeight, WarrantyWeight, PaymentTermsWeight) = (weights.Price, weights.Delivery, weights.Warranty, weights.PaymentTerms);
        var ids = suppliers.Select(s => s.Id).ToHashSet();
        _invitations.RemoveAll(i => !ids.Contains(i.SupplierId));
        foreach (var id in ids.Where(id => _invitations.All(i => i.SupplierId != id)))
            _invitations.Add(new RfqInvitation(Id, id));
        UpdatedAt = now;
    }

    public void Publish(DateTimeOffset now)
    {
        if (Status != RfqStatus.Draft) throw Fail.Transition("RFQ", Status, "publish");
        new Validator()
            .Check(_invitations.Count > 0, "supplierIds", "Invite at least one supplier.")
            .Check(Deadline is not null, "deadline", "Set a quotation deadline.")
            .Check(Deadline is null || Deadline > now, "deadline", "The deadline must be in the future.")
            .ThrowIfInvalid();
        Status = RfqStatus.Open;
        PublishedAt = UpdatedAt = now;
        foreach (var invitation in _invitations) invitation.Send(now);
    }

    public void RequireAcceptingQuotes(DateTimeOffset now)
    {
        if (Status != RfqStatus.Open) throw Fail.Conflict("rfq.not_open", "This RFQ is not open for quotations.");
        if (now > Deadline) throw Fail.Conflict("rfq.deadline_passed", "The quotation deadline has passed.");
    }

    public RfqInvitation InvitationFor(Guid supplierId) =>
        _invitations.FirstOrDefault(i => i.SupplierId == supplierId) ?? throw Fail.NotFound("Invitation");

    public void Close(string? earlyReason, DateTimeOffset now)
    {
        if (Status != RfqStatus.Open) throw Fail.Transition("RFQ", Status, "close");
        if (now < Deadline && string.IsNullOrWhiteSpace(earlyReason) && _invitations.Any(i => i.Status == InvitationStatus.Invited))
            throw Fail.Validation("reason", "Suppliers are still due to respond. Give a reason for closing before the deadline.");
        Status = RfqStatus.Closed;
        StatusReason = earlyReason?.Trim();
        ClosedAt = UpdatedAt = now;
    }

    public void Evaluate(IReadOnlyCollection<QuotationVersion> versions, ScoringWeights weights, DateTimeOffset now)
    {
        if (Status is not (RfqStatus.Closed or RfqStatus.Evaluated)) throw Fail.Transition("RFQ", Status, "evaluate");
        if (versions.Count == 0) throw Fail.Rule("rfq.no_quotations", "No quotations were received, so there is nothing to evaluate.");
        var check = new Validator();
        CheckWeights(check, weights);
        check.ThrowIfInvalid();
        (PriceWeight, DeliveryWeight, WarrantyWeight, PaymentTermsWeight) = (weights.Price, weights.Delivery, weights.Warranty, weights.PaymentTerms);
        _scores.Clear();
        _scores.AddRange(QuotationScoring.Score(Id, versions, weights));
        Status = RfqStatus.Evaluated;
        UpdatedAt = now;
    }

    public void MarkAwarded(DateTimeOffset now)
    {
        if (Status != RfqStatus.Evaluated) throw Fail.Transition("RFQ", Status, "award");
        Status = RfqStatus.Awarded;
        UpdatedAt = now;
    }

    public void ReopenForAward(DateTimeOffset now)
    {
        if (Status != RfqStatus.Awarded) throw Fail.Transition("RFQ", Status, "reopen");
        Status = RfqStatus.Evaluated;
        UpdatedAt = now;
    }

    public void Cancel(string reason, DateTimeOffset now)
    {
        if (Status is RfqStatus.Awarded or RfqStatus.Cancelled) throw Fail.Transition("RFQ", Status, "cancel");
        Status = RfqStatus.Cancelled;
        StatusReason = reason.Trim();
        UpdatedAt = now;
    }

    private static void CheckWeights(Validator check, ScoringWeights w) => check
        .Check(w.Price >= 0 && w.Delivery >= 0 && w.Warranty >= 0 && w.PaymentTerms >= 0, "weights", "Weights cannot be negative.")
        .Check(w.Price + w.Delivery + w.Warranty + w.PaymentTerms == 100, "weights", "Scoring weights must add up to 100.");
}

public sealed class RfqLine : Entity
{
    private RfqLine() { }

    internal RfqLine(Guid rfqId, RequisitionLine source)
    {
        RfqId = rfqId;
        RequisitionLineId = source.Id;
        LineNo = source.LineNo;
        Description = source.Description;
        Specification = source.Specification;
        Quantity = source.Quantity;
        UnitId = source.UnitId;
    }

    public Guid RfqId { get; private set; }
    public Guid RequisitionLineId { get; private set; }
    public int LineNo { get; private set; }
    public string Description { get; private set; } = "";
    public string? Specification { get; private set; }
    public decimal Quantity { get; private set; }
    public Guid UnitId { get; private set; }
    public Unit? Unit { get; private set; }
}

public sealed class RfqInvitation : Entity
{
    private RfqInvitation() { }
    internal RfqInvitation(Guid rfqId, Guid supplierId) => (RfqId, SupplierId) = (rfqId, supplierId);

    public Guid RfqId { get; private set; }
    public Guid SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }
    public InvitationStatus Status { get; private set; } = InvitationStatus.Pending;
    public DateTimeOffset? InvitedAt { get; private set; }
    public DateTimeOffset? RespondedAt { get; private set; }

    internal void Send(DateTimeOffset now) => (Status, InvitedAt) = (InvitationStatus.Invited, now);
    public void MarkQuoted(DateTimeOffset now) => (Status, RespondedAt) = (InvitationStatus.Quoted, now);

    public void Decline(DateTimeOffset now)
    {
        if (Status == InvitationStatus.Quoted) throw Fail.Conflict("rfq.already_quoted", "You already submitted a quotation for this RFQ.");
        (Status, RespondedAt) = (InvitationStatus.Declined, now);
    }
}
