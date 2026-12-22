using System.Net;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Application.Sourcing;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.IntegrationTests;

public sealed class SourcingTests
{
    [Fact]
    public async Task Quotes_are_sealed_revisable_and_invisible_to_competitors()
    {
        var w = await World.CreateAsync();
        var rfq = await w.PublishedAsync((await w.ApprovedAsync()).Id);
        await w.SupplierUsers[0].QuoteAsync(rfq, 2_950m);
        var revised = await w.SupplierUsers[0].QuoteAsync(rfq, 2_900m);
        Assert.Equal([2, 1], revised.Versions.Select(v => v.VersionNo));
        await w.SupplierUsers[1].QuoteAsync(rfq, 2_850m);

        var sealedUntilClose = await w.Procurement.FailGetAsync($"/rfqs/{rfq.Id}/quotations", HttpStatusCode.Conflict);
        Assert.Equal("rfq.sealed", sealedUntilClose.Code);
        var mine = await (await w.SupplierUsers[1].SendAsync(HttpMethod.Get, $"/portal/invitations/{rfq.Id}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("2900", mine);
        Assert.DoesNotContain(w.Suppliers[0].Name, mine);
        await w.SupplierUsers[1].FailGetAsync($"/rfqs/{rfq.Id}", HttpStatusCode.Forbidden);

        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/close", new ReasonRequest(rfq.RowVersion, "Closing early by agreement."));
        var comparison = await w.Procurement.GetAsync<RfqComparison>($"/rfqs/{rfq.Id}/quotations");
        Assert.Equal([28_500m, 29_000m], comparison.Quotes.Select(q => q.Total));
    }

    [Fact]
    public async Task A_supplier_who_was_not_invited_sees_nothing()
    {
        var w = await World.CreateAsync();
        var other = await World.CreateAsync();
        var rfq = await w.PublishedAsync((await w.ApprovedAsync()).Id);
        await other.SupplierUsers[0].FailGetAsync($"/portal/invitations/{rfq.Id}", HttpStatusCode.NotFound);
        await other.SupplierUsers[0].FailPostAsync($"/portal/invitations/{rfq.Id}/quote", rfq.Quote(1m), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Quotes_after_the_deadline_are_refused_and_the_scheduler_closes_the_rfq()
    {
        var w = await World.CreateAsync();
        var rfq = await w.PublishedAsync((await w.ApprovedAsync()).Id);
        await w.SupplierUsers[0].QuoteAsync(rfq, 2_950m);
        await TestHost.Instance.DbAsync(db => db.Rfqs.Where(r => r.Id == rfq.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Deadline, DateTimeOffset.UtcNow.AddMinutes(-1))));
        var late = await w.SupplierUsers[1].FailPostAsync($"/portal/invitations/{rfq.Id}/quote", rfq.Quote(2_000m), HttpStatusCode.Conflict);
        Assert.Equal("rfq.deadline_passed", late.Code);
        var revision = await w.SupplierUsers[0].FailPostAsync($"/portal/invitations/{rfq.Id}/quote", rfq.Quote(2_000m), HttpStatusCode.Conflict);
        Assert.Equal("rfq.deadline_passed", revision.Code);

        await TestHost.Instance.InScopeAsync(s => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<RfqService>(s).CloseExpiredAsync(default));
        Assert.Equal(RfqStatus.Closed, (await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}")).Status);
    }

    [Fact]
    public async Task Only_approved_requests_can_be_sourced_and_only_once()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        await w.Procurement.FailPostAsync("/rfqs", new CreateRfqRequest(submitted.Id), HttpStatusCode.Conflict);
        var approved = await w.ApprovedAsync();
        await w.Procurement.PostAsync<RfqDto>("/rfqs", new CreateRfqRequest(approved.Id));
        Assert.Equal("rfq.exists", (await w.Procurement.FailPostAsync("/rfqs", new CreateRfqRequest(approved.Id), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task Scoring_is_transparent_and_follows_the_weights()
    {
        var w = await World.CreateAsync();
        var rfq = await w.PublishedAsync((await w.ApprovedAsync()).Id);
        await w.SupplierUsers[0].QuoteAsync(rfq, 2_000m, days: 40);
        await w.SupplierUsers[1].QuoteAsync(rfq, 4_000m, days: 10);
        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        rfq = await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/close", new ReasonRequest(rfq.RowVersion, "Everyone has replied."));
        var onPrice = await w.Procurement.PostAsync<RfqComparison>($"/rfqs/{rfq.Id}/evaluate", new EvaluateRequest(new ScoringWeights(100, 0, 0, 0), rfq.RowVersion));
        Assert.Equal((w.Suppliers[0].Id, 100m), (onPrice.Quotes[0].SupplierId, onPrice.Quotes[0].Score!.Weighted));
        Assert.Equal(50m, onPrice.Quotes[1].Score!.Weighted);

        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        var onSpeed = await w.Procurement.PostAsync<RfqComparison>($"/rfqs/{rfq.Id}/evaluate", new EvaluateRequest(new ScoringWeights(0, 100, 0, 0), rfq.RowVersion));
        Assert.Equal((w.Suppliers[1].Id, 25m), (onSpeed.Quotes[0].SupplierId, onSpeed.Quotes[1].Score!.Weighted));
        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        await w.Procurement.FailPostAsync($"/rfqs/{rfq.Id}/evaluate", new EvaluateRequest(new ScoringWeights(50, 20, 20, 20), rfq.RowVersion), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task An_award_needs_approval_before_an_order_can_exist()
    {
        var w = await World.CreateAsync();
        var rfq = await w.ProposedAsync((await w.ApprovedAsync()).Id, 2_850m);
        Assert.Equal("po.no_award", (await w.Procurement.FailPostAsync("/purchase-orders", new CreateOrderRequest(rfq.Id, null, null, null), HttpStatusCode.Conflict)).Code);

        await w.Manager.DecideAsync(rfq.Awards.Single().Id, "reject", "Ask for a longer warranty.");
        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        Assert.Equal((RfqStatus.Evaluated, AwardStatus.Rejected), (rfq.Status, rfq.Awards.Single().Status));

        var quotes = await w.Procurement.GetAsync<RfqComparison>($"/rfqs/{rfq.Id}/quotations");
        rfq = await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/award", new AwardRequest(quotes.Quotes[0].QuotationId, "Warranty confirmed by phone.", rfq.RowVersion));
        await w.Manager.DecideAsync(rfq.Awards.First(a => a.Status == AwardStatus.PendingApproval).Id, "approve");
        var order = await w.Procurement.PostAsync<OrderDto>("/purchase-orders", new CreateOrderRequest(rfq.Id, null, null, null));
        Assert.Matches(@"^PO-\d{4}-\d{6}$", order.Reference);
        Assert.Equal("po.exists", (await w.Procurement.FailPostAsync("/purchase-orders", new CreateOrderRequest(rfq.Id, null, null, null), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task Cancelling_an_rfq_frees_the_request_for_new_sourcing()
    {
        var w = await World.CreateAsync();
        var approved = await w.ApprovedAsync();
        var rfq = await w.PublishedAsync(approved.Id);
        await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/cancel", new ReasonRequest(rfq.RowVersion, "Specification has changed."));
        await w.Procurement.PostAsync<RfqDto>("/rfqs", new CreateRfqRequest(approved.Id));
        await w.AssertBudgetAsync(available: 70_000m, reserved: 30_000m);
    }
}
