using System.Net;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Domain.Purchasing;

namespace ProcureFlow.IntegrationTests;

public sealed class OrderTests
{
    [Fact]
    public async Task Issuing_commits_the_order_total_and_releases_the_surplus()
    {
        var w = await World.CreateAsync();
        var draft = await w.DraftOrderAsync();
        Assert.Equal("invalid_transition", (await w.Procurement.FailPostAsync($"/purchase-orders/{draft.Id}/issue", new VersionedRequest(draft.RowVersion), HttpStatusCode.Conflict)).Code);
        var pending = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{draft.Id}/submit", new VersionedRequest(draft.RowVersion));
        Assert.Equal("po.not_approved", (await w.Procurement.FailPostAsync($"/purchase-orders/{draft.Id}/issue", new VersionedRequest(pending.RowVersion), HttpStatusCode.Conflict)).Code);
        await w.SupplierUsers[1].FailGetAsync($"/purchase-orders/{draft.Id}", HttpStatusCode.NotFound);

        await w.FinanceOfficer.DecideAsync(draft.Id, "approve");
        await w.AssertBudgetAsync(available: 70_000m, reserved: 30_000m);
        var approved = await w.OrderAsync(draft.Id);
        var key = Guid.NewGuid().ToString();
        var issued = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{draft.Id}/issue", new VersionedRequest(approved.RowVersion), key);
        await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{draft.Id}/issue", new VersionedRequest(approved.RowVersion), key);
        Assert.Equal((PurchaseOrderStatus.Issued, 28_500m), (issued.Status, issued.OutstandingCommitment));
        await w.AssertBudgetAsync(available: 71_500m, committed: 28_500m);
    }

    [Fact]
    public async Task Suppliers_see_only_their_own_orders()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.SupplierUsers[0].FailGetAsync($"/purchase-orders/{order.Id}", HttpStatusCode.NotFound);
        await w.SupplierUsers[0].FailGetAsync($"/purchase-orders/{order.Id}/pdf", HttpStatusCode.NotFound);
        Assert.Empty((await w.SupplierUsers[0].GetAsync<PagedResult<OrderListItem>>("/purchase-orders")).Items);
        var own = await w.SupplierUsers[1].GetAsync<OrderDto>($"/purchase-orders/{order.Id}");
        Assert.Null(own.OutstandingCommitment);
        Assert.Empty(own.Approvals);
        await w.Manager.FailGetAsync($"/purchase-orders/{(await (await World.CreateAsync()).DraftOrderAsync()).Id}", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_pdf_is_a_real_document()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        var response = await w.SupplierUsers[1].SendAsync(HttpMethod.Get, $"/purchase-orders/{order.Id}/pdf");
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 5_000);
        Assert.Equal("%PDF-"u8.ToArray(), bytes[..5]);
    }

    [Fact]
    public async Task An_order_above_the_reservation_needs_budget_reapproval()
    {
        var w = await World.CreateAsync(budget: 35_000m);
        var draft = await w.DraftOrderAsync(estimate: 3_000m, price: 3_200m);
        await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{draft.Id}/submit", new VersionedRequest(draft.RowVersion));
        var approval = await w.FinanceOfficer.PendingAsync(draft.Id);
        Assert.NotNull(approval.Budget);
        await w.FinanceOfficer.DecideAsync(draft.Id, "approve");
        await w.AssertBudgetAsync(available: 3_000m, reserved: 32_000m);

        var poor = await World.CreateAsync(budget: 31_000m);
        var tooBig = await poor.DraftOrderAsync(estimate: 3_000m, price: 3_200m);
        await poor.Procurement.PostAsync<OrderDto>($"/purchase-orders/{tooBig.Id}/submit", new VersionedRequest(tooBig.RowVersion));
        var blocked = await poor.FinanceOfficer.PendingAsync(tooBig.Id);
        Assert.Equal("budget.insufficient", (await poor.FinanceOfficer.FailPostAsync($"/approvals/{blocked.Id}/approve",
            new DecisionRequest(blocked.RowVersion, null), HttpStatusCode.UnprocessableEntity)).Code);
        await poor.AssertBudgetAsync(available: 1_000m, reserved: 30_000m);
    }

    [Fact]
    public async Task Amendments_are_versioned_approved_and_never_rewrite_the_issued_order()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        var amended = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/amend", new AmendOrderRequest("Two more units are needed.",
            order.Current.DeliveryAddress, order.Current.ExpectedDeliveryDate, order.Current.Terms, 0, [new AmendLine(1, 12, 2_850m)], order.RowVersion));
        Assert.Equal((1, 28_500m), (amended.Current.VersionNo, amended.Current.Total));
        Assert.Equal("po.not_approved", (await w.Procurement.FailPostAsync($"/purchase-orders/{order.Id}/issue", new VersionedRequest(amended.RowVersion), HttpStatusCode.Conflict)).Code);
        await w.AssertBudgetAsync(available: 71_500m, committed: 28_500m);

        await w.FinanceOfficer.DecideAsync(order.Id, "approve");
        var ready = await w.OrderAsync(order.Id);
        var issued = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/issue", new VersionedRequest(ready.RowVersion));
        Assert.Equal((2, 34_200m, PurchaseOrderStatus.Issued), (issued.Current.VersionNo, issued.Current.Total, issued.Status));
        var original = issued.Versions.Single(v => v.VersionNo == 1);
        Assert.Equal((PurchaseOrderVersionStatus.Superseded, 10m, 28_500m), (original.Status, original.Lines[0].Quantity, original.Total));
        await w.AssertBudgetAsync(available: 65_800m, committed: 34_200m);
    }

    [Fact]
    public async Task A_refused_amendment_leaves_the_order_in_force()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/amend", new AmendOrderRequest("Supplier asked for a higher price.",
            order.Current.DeliveryAddress, order.Current.ExpectedDeliveryDate, order.Current.Terms, 0, [new AmendLine(1, 10, 3_500m)], order.RowVersion));
        await w.FinanceOfficer.DecideAsync(order.Id, "reject", "Hold the supplier to the quote.");
        var after = await w.OrderAsync(order.Id);
        Assert.Equal((PurchaseOrderStatus.Acknowledged, 1, 28_500m), (after.Status, after.Current.VersionNo, after.Current.Total));
        Assert.Null(after.PendingAmendment);
        await w.AssertBudgetAsync(available: 71_500m, committed: 28_500m);
    }

    [Fact]
    public async Task Cancelling_an_issued_order_releases_the_commitment()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        var cancelled = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/cancel", new CancelOrderRequest("The project was stopped.", false, order.RowVersion));
        Assert.Equal((PurchaseOrderStatus.Cancelled, 0m), (cancelled.Status, cancelled.OutstandingCommitment));
        await w.AssertBudgetAsync(available: 100_000m);
    }

    [Fact]
    public async Task A_declined_order_can_go_back_to_sourcing_with_its_budget()
    {
        var w = await World.CreateAsync();
        var order = await w.ApprovedOrderAsync();
        order = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/issue", new VersionedRequest(order.RowVersion));
        var seen = await w.SupplierUsers[1].GetAsync<OrderDto>($"/purchase-orders/{order.Id}");
        await w.SupplierUsers[1].PostAsync<OrderDto>($"/purchase-orders/{order.Id}/decline", new ReasonRequest(seen.RowVersion, "Out of stock until March."));
        order = await w.OrderAsync(order.Id);
        Assert.Equal((PurchaseOrderStatus.Declined, "Out of stock until March."), (order.Status, order.StatusReason));

        await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/cancel", new CancelOrderRequest("Choosing the next supplier.", true, order.RowVersion));
        await w.AssertBudgetAsync(available: 71_500m, reserved: 28_500m);
        var rfq = await w.Procurement.GetAsync<Application.Sourcing.RfqDto>($"/rfqs/{order.RfqId}");
        Assert.Equal(Domain.Sourcing.RfqStatus.Evaluated, rfq.Status);
    }

    [Fact]
    public async Task Issuing_queues_one_message_for_the_supplier_even_when_retried()
    {
        var w = await World.CreateAsync();
        var order = await w.ApprovedOrderAsync();
        var before = await CountAsync(order.Reference);
        var key = Guid.NewGuid().ToString();
        for (var i = 0; i < 2; i++)
            await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/issue", new VersionedRequest(order.RowVersion), key);
        Assert.Equal((0, 1), (before, await CountAsync(order.Reference)));

        static Task<int> CountAsync(string reference) =>
            TestHost.Instance.DbAsync(db => db.OutboxMessages.CountAsync(m => m.PayloadJson.Contains(reference) && m.PayloadJson.Contains("New purchase order")));
    }
}
