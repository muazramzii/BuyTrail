using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.UnitTests;

public sealed class SourcingTests
{
    [Fact]
    public void Quotes_are_refused_after_the_deadline_and_revisions_are_kept()
    {
        var (rfq, suppliers) = Documents.OpenRfq(Documents.Approved((2, 50, 0)));
        var quotation = Documents.Quote(rfq, suppliers[0], 45);
        var offer = new QuotationOffer(0, 1, 1, 1, Documents.Today.AddDays(30), null, [.. rfq.Lines.Select(l => new QuotationLineInput(l.Id, 40, 0))]);
        quotation.Submit(rfq, offer, Guid.NewGuid(), Documents.Now.AddDays(5));
        Assert.Equal([90m, 80m], quotation.Versions.OrderBy(v => v.VersionNo).Select(v => v.Total));
        Assert.Equal("rfq.deadline_passed", Assert.Throws<AppException>(() => quotation.Submit(rfq, offer, Guid.NewGuid(), Documents.Now.AddDays(5).AddSeconds(1))).Code);
    }

    [Fact]
    public void Every_line_must_be_priced_once()
    {
        var (rfq, suppliers) = Documents.OpenRfq(Documents.Approved((2, 50, 0), (1, 20, 0)));
        var quotation = new Quotation("Q", rfq.Id, suppliers[0].Id, Documents.Now);
        var first = rfq.Lines.First().Id;
        foreach (var lines in new QuotationLineInput[][] { [new(first, 1, 0)], [new(first, 1, 0), new(first, 2, 0)], [] })
            Assert.Throws<AppException>(() => quotation.Submit(rfq, new QuotationOffer(0, 1, 1, 1, Documents.Today.AddDays(1), null, lines), Guid.NewGuid(), Documents.Now));
        Assert.Empty(quotation.Versions);
    }

    [Fact]
    public void Scores_compare_each_quote_with_the_best_on_each_criterion()
    {
        var (rfq, suppliers) = Documents.OpenRfq(Documents.Approved((1, 100, 0)), 2);
        var cheap = Documents.Quote(rfq, suppliers[0], 80, days: 20, warranty: 12, terms: 30);
        var fast = Documents.Quote(rfq, suppliers[1], 100, days: 10, warranty: 24, terms: 30);
        rfq.Close(null, Documents.Now.AddDays(6));
        rfq.Evaluate([cheap.CurrentVersion!, fast.CurrentVersion!], new ScoringWeights(60, 20, 10, 10), Documents.Now);
        var a = rfq.Scores.Single(s => s.QuotationId == cheap.Id);
        var b = rfq.Scores.Single(s => s.QuotationId == fast.Id);
        Assert.Equal((100m, 50m, 50m, 100m, 85m, 2), (a.PriceScore, a.DeliveryScore, a.WarrantyScore, a.PaymentTermsScore, a.WeightedScore, a.Rank));
        Assert.Equal((80m, 100m, 100m, 100m, 88m, 1), (b.PriceScore, b.DeliveryScore, b.WarrantyScore, b.PaymentTermsScore, b.WeightedScore, b.Rank));
    }

    [Fact]
    public void Early_close_needs_a_reason_while_suppliers_still_owe_a_reply()
    {
        var (rfq, _) = Documents.OpenRfq(Documents.Approved((1, 100, 0)));
        Assert.Throws<AppException>(() => rfq.Close(null, Documents.Now));
        rfq.Close("Budget holder asked to stop.", Documents.Now);
        Assert.Equal("rfq.no_quotations", Assert.Throws<AppException>(() => rfq.Evaluate([], ScoringWeights.Default, Documents.Now)).Code);
    }
}
