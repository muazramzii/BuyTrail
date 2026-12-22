using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;

namespace ProcureFlow.Domain.Sourcing;

public sealed record QuotationLineInput(Guid RfqLineId, decimal UnitPrice, decimal TaxRate);

public sealed record QuotationOffer(
    decimal ShippingAmount, int DeliveryDays, int WarrantyMonths, int PaymentTermDays,
    DateOnly ValidUntil, string? Terms, IReadOnlyList<QuotationLineInput> Lines);

/// <summary>A supplier's response to one RFQ. Every revision is kept.</summary>
public sealed class Quotation : Aggregate
{
    private readonly List<QuotationVersion> _versions = [];

    private Quotation() { }

    public Quotation(string reference, Guid rfqId, Guid supplierId, DateTimeOffset now)
    {
        Reference = reference;
        RfqId = rfqId;
        SupplierId = supplierId;
        CreatedAt = now;
    }

    public string Reference { get; private set; } = "";
    public Guid RfqId { get; private set; }
    public Rfq? Rfq { get; private set; }
    public Guid SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }
    public int CurrentVersionNo { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public IReadOnlyCollection<QuotationVersion> Versions => _versions;
    public QuotationVersion? CurrentVersion => _versions.FirstOrDefault(v => v.VersionNo == CurrentVersionNo);

    public QuotationVersion Submit(Rfq rfq, QuotationOffer offer, Guid userId, DateTimeOffset now)
    {
        rfq.RequireAcceptingQuotes(now);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var check = new Validator()
            .Check(offer.ShippingAmount is >= 0 and <= 100_000_000, "shippingAmount", "Shipping must be zero or more.")
            .Check(offer.DeliveryDays is >= 0 and <= 730, "deliveryDays", "Delivery must be between 0 and 730 days.")
            .Check(offer.WarrantyMonths is >= 0 and <= 240, "warrantyMonths", "Warranty must be between 0 and 240 months.")
            .Check(offer.PaymentTermDays is >= 0 and <= 365, "paymentTermDays", "Payment terms must be between 0 and 365 days.")
            .Check(offer.ValidUntil >= today, "validUntil", "Validity must end today or later.")
            .Text(offer.Terms, "terms", "Terms", 4000, required: false);
        var byLine = offer.Lines.GroupBy(l => l.RfqLineId).ToDictionary(g => g.Key, g => g.ToList());
        check.Check(byLine.Count == rfq.Lines.Count && byLine.All(g => g.Value.Count == 1 && rfq.Lines.Any(l => l.Id == g.Key)),
            "lines", "Quote exactly one price for every line in the RFQ.");
        foreach (var line in offer.Lines)
        {
            check.Check(line.UnitPrice is > 0 and <= 100_000_000, "lines", "Each unit price must be greater than zero.")
                .Check(line.TaxRate is >= 0 and <= 100, "lines", "Tax must be between 0 and 100 percent.");
        }
        check.ThrowIfInvalid();

        CurrentVersionNo++;
        var version = new QuotationVersion(this, rfq, offer, userId, now);
        _versions.Add(version);
        return version;
    }
}

public sealed class QuotationVersion : Entity, IAppendOnly
{
    private readonly List<QuotationLine> _lines = [];

    private QuotationVersion() { }

    internal QuotationVersion(Quotation quotation, Rfq rfq, QuotationOffer offer, Guid userId, DateTimeOffset now)
    {
        QuotationId = quotation.Id;
        VersionNo = quotation.CurrentVersionNo;
        ShippingAmount = Money.Round(offer.ShippingAmount);
        DeliveryDays = offer.DeliveryDays;
        WarrantyMonths = offer.WarrantyMonths;
        PaymentTermDays = offer.PaymentTermDays;
        ValidUntil = offer.ValidUntil;
        Terms = offer.Terms?.Trim();
        SubmittedById = userId;
        SubmittedAt = now;
        foreach (var rfqLine in rfq.Lines.OrderBy(l => l.LineNo))
            _lines.Add(new QuotationLine(Id, rfqLine, offer.Lines.Single(l => l.RfqLineId == rfqLine.Id)));
        Subtotal = _lines.Sum(l => l.NetAmount);
        TaxTotal = _lines.Sum(l => l.TaxAmount);
        Total = Subtotal + TaxTotal + ShippingAmount;
    }

    public Guid QuotationId { get; private set; }
    public int VersionNo { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal TaxTotal { get; private set; }
    public decimal ShippingAmount { get; private set; }
    public decimal Total { get; private set; }
    public int DeliveryDays { get; private set; }
    public int WarrantyMonths { get; private set; }
    public int PaymentTermDays { get; private set; }
    public DateOnly ValidUntil { get; private set; }
    public string? Terms { get; private set; }
    public Guid SubmittedById { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public IReadOnlyCollection<QuotationLine> Lines => _lines;
}

public sealed class QuotationLine : Entity, IAppendOnly
{
    private QuotationLine() { }

    internal QuotationLine(Guid versionId, RfqLine rfqLine, QuotationLineInput input)
    {
        QuotationVersionId = versionId;
        RfqLineId = rfqLine.Id;
        LineNo = rfqLine.LineNo;
        Quantity = rfqLine.Quantity;
        UnitPrice = input.UnitPrice;
        TaxRate = input.TaxRate;
        NetAmount = Money.LineNet(Quantity, UnitPrice);
        TaxAmount = Money.Tax(NetAmount, TaxRate);
    }

    public Guid QuotationVersionId { get; private set; }
    public Guid RfqLineId { get; private set; }
    public RfqLine? RfqLine { get; private set; }
    public int LineNo { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal NetAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
}

public sealed class QuotationScore : Entity
{
    private QuotationScore() { }

    internal QuotationScore(Guid rfqId, Guid quotationId, Guid versionId, decimal price, decimal delivery, decimal warranty, decimal terms, decimal total)
    {
        RfqId = rfqId;
        QuotationId = quotationId;
        QuotationVersionId = versionId;
        PriceScore = price;
        DeliveryScore = delivery;
        WarrantyScore = warranty;
        PaymentTermsScore = terms;
        WeightedScore = total;
    }

    public Guid RfqId { get; private set; }
    public Guid QuotationId { get; private set; }
    public Guid QuotationVersionId { get; private set; }
    public decimal PriceScore { get; private set; }
    public decimal DeliveryScore { get; private set; }
    public decimal WarrantyScore { get; private set; }
    public decimal PaymentTermsScore { get; private set; }
    public decimal WeightedScore { get; private set; }
    public int Rank { get; internal set; }
}

/// <summary>
/// Scores each criterion 0 to 100 against the best offer. Lower is better for price and delivery,
/// higher is better for warranty and payment terms.
/// </summary>
public static class QuotationScoring
{
    public static IReadOnlyList<QuotationScore> Score(Guid rfqId, IReadOnlyCollection<QuotationVersion> versions, ScoringWeights weights)
    {
        var minTotal = versions.Min(v => v.Total);
        // Same-day delivery counts as one day so the ratio stays defined.
        var minDays = versions.Min(v => Math.Max(v.DeliveryDays, 1));
        var maxWarranty = versions.Max(v => v.WarrantyMonths);
        var maxTerms = versions.Max(v => v.PaymentTermDays);

        var scores = versions.Select(v =>
        {
            var price = Ratio(minTotal, v.Total);
            var delivery = Ratio(minDays, Math.Max(v.DeliveryDays, 1));
            var warranty = maxWarranty == 0 ? 100m : Ratio(v.WarrantyMonths, maxWarranty);
            var terms = maxTerms == 0 ? 100m : Ratio(v.PaymentTermDays, maxTerms);
            var total = Math.Round(
                (price * weights.Price + delivery * weights.Delivery + warranty * weights.Warranty + terms * weights.PaymentTerms) / 100m,
                2, MidpointRounding.AwayFromZero);
            return new QuotationScore(rfqId, v.QuotationId, v.Id, price, delivery, warranty, terms, total);
        }).OrderByDescending(s => s.WeightedScore).ThenByDescending(s => s.PriceScore).ToList();

        for (var i = 0; i < scores.Count; i++) scores[i].Rank = i + 1;
        return scores;
    }

    private static decimal Ratio(decimal numerator, decimal denominator) =>
        Math.Round(numerator / denominator * 100m, 2, MidpointRounding.AwayFromZero);
}

public enum AwardStatus { PendingApproval, Approved, Rejected, Superseded }

public sealed class Award : Aggregate
{
    private Award() { }

    public Award(Rfq rfq, Quotation quotation, QuotationVersion version, string reason, Guid userId, DateTimeOffset now)
    {
        if (rfq.Status != RfqStatus.Evaluated) throw Fail.Transition("RFQ", rfq.Status, "award");
        new Validator().Text(reason, "reason", "Award reason", 2000, min: 10).ThrowIfInvalid();
        RfqId = rfq.Id;
        QuotationId = quotation.Id;
        QuotationVersionId = version.Id;
        SupplierId = quotation.SupplierId;
        Amount = version.Total;
        Reason = reason.Trim();
        CreatedById = userId;
        CreatedAt = now;
    }

    public Guid RfqId { get; private set; }
    public Rfq? Rfq { get; private set; }
    public Guid QuotationId { get; private set; }
    public Quotation? Quotation { get; private set; }
    public Guid QuotationVersionId { get; private set; }
    public QuotationVersion? QuotationVersion { get; private set; }
    public Guid SupplierId { get; private set; }
    public Supplier? Supplier { get; private set; }
    public decimal Amount { get; private set; }
    public string Reason { get; private set; } = "";
    public AwardStatus Status { get; private set; } = AwardStatus.PendingApproval;
    public string? StatusReason { get; private set; }
    public Guid CreatedById { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }

    public void Approve(DateTimeOffset now) => Decide(AwardStatus.Approved, null, now);
    public void Reject(string reason, DateTimeOffset now) => Decide(AwardStatus.Rejected, reason, now);

    public void Supersede(string reason)
    {
        Status = AwardStatus.Superseded;
        StatusReason = reason;
    }

    private void Decide(AwardStatus status, string? reason, DateTimeOffset now)
    {
        if (Status != AwardStatus.PendingApproval) throw Fail.Transition("award", Status, status == AwardStatus.Approved ? "approve" : "reject");
        Status = status;
        StatusReason = reason;
        DecidedAt = now;
    }
}
