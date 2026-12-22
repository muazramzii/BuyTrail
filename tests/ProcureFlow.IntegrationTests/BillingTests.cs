using System.Net;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Invoicing;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Application.Receiving;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;

namespace ProcureFlow.IntegrationTests;

public sealed class ReceivingTests
{
    [Fact]
    public async Task Partial_deliveries_add_up_and_over_receipt_is_refused()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, accepted: 6, rejected: 1);
        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, (await w.OrderAsync(order.Id)).Status);

        var tooMany = await w.Receiver.PostAsync<ReceiptDto>("/goods-receipts", Flow.Delivery(order.Id, 5));
        Assert.Equal("receipt.over_receipt", (await w.Receiver.FailPostAsync($"/goods-receipts/{tooMany.Id}/post", new VersionedRequest(tooMany.RowVersion), HttpStatusCode.UnprocessableEntity)).Code);

        await w.ReceiveAsync(order.Id, accepted: 4);
        var done = await w.OrderAsync(order.Id);
        Assert.Equal((PurchaseOrderStatus.Received, 10m, 1m), (done.Status, done.Current.Lines[0].Accepted, done.Current.Lines[0].Rejected));
        Assert.Equal("receipt.order_not_receivable", (await w.Receiver.FailPostAsync("/goods-receipts", Flow.Delivery(order.Id, 1), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task Two_receipts_posted_at_once_cannot_both_fill_the_same_gap()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        var drafts = new List<ReceiptDto>();
        for (var i = 0; i < 4; i++) drafts.Add(await w.Receiver.PostAsync<ReceiptDto>("/goods-receipts", Flow.Delivery(order.Id, 4)));
        var responses = await Task.WhenAll(drafts.Select(d => w.Receiver.SendAsync(HttpMethod.Post, $"/goods-receipts/{d.Id}/post", new VersionedRequest(d.RowVersion))));
        Assert.Equal(2, responses.Count(r => r.IsSuccessStatusCode));
        Assert.Equal(8m, (await w.OrderAsync(order.Id)).Current.Lines[0].Accepted);
    }

    [Fact]
    public async Task A_repeated_post_returns_the_same_receipt()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        var draft = await w.Receiver.PostAsync<ReceiptDto>("/goods-receipts", Flow.Delivery(order.Id, 5));
        var key = Guid.NewGuid().ToString();
        var first = await w.Receiver.PostAsync<ReceiptDto>($"/goods-receipts/{draft.Id}/post", new VersionedRequest(draft.RowVersion), key);
        var retry = await w.Receiver.PostAsync<ReceiptDto>($"/goods-receipts/{draft.Id}/post", new VersionedRequest(draft.RowVersion), key);
        Assert.Equal(first.PostedAt, retry.PostedAt);
        Assert.Equal(5m, (await w.OrderAsync(order.Id)).Current.Lines[0].Accepted);
        var edit = Flow.Delivery(order.Id, 1) with { RowVersion = first.RowVersion };
        Assert.Equal("invalid_transition", (await w.Receiver.FailPutAsync($"/goods-receipts/{draft.Id}", edit, HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task Reversal_is_authorised_and_blocked_once_invoiced()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        var receipt = await w.ReceiveAsync(order.Id, 6);
        await w.Receiver.FailPostAsync($"/goods-receipts/{receipt.Id}/reverse", new ReasonRequest(receipt.RowVersion, "Counted wrongly."), HttpStatusCode.Forbidden);
        var reversed = await w.Procurement.PostAsync<ReceiptDto>($"/goods-receipts/{receipt.Id}/reverse", new ReasonRequest(receipt.RowVersion, "Counted wrongly."));
        Assert.Equal(GoodsReceiptStatus.Reversed, reversed.Status);
        Assert.Equal((PurchaseOrderStatus.Acknowledged, 0m), ((await w.OrderAsync(order.Id)).Status, (await w.OrderAsync(order.Id)).Current.Lines[0].Accepted));

        var second = await w.ReceiveAsync(order.Id, 6);
        await w.InvoiceAsync(order.Id, 6, 2_850m);
        Assert.Equal("receipt.already_invoiced",
            (await w.Procurement.FailPostAsync($"/goods-receipts/{second.Id}/reverse", new ReasonRequest(second.RowVersion, "Counted wrongly."), HttpStatusCode.UnprocessableEntity)).Code);
    }

    [Fact]
    public async Task Receiving_officers_act_only_on_their_assigned_departments()
    {
        var w = await World.CreateAsync();
        var other = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await other.Receiver.FailPostAsync("/goods-receipts", Flow.Delivery(order.Id, 1), HttpStatusCode.NotFound);
        var receipt = await w.ReceiveAsync(order.Id, 2);
        await other.Receiver.FailGetAsync($"/goods-receipts/{receipt.Id}", HttpStatusCode.NotFound);
    }
}

public sealed class InvoiceTests
{
    [Fact]
    public async Task Billing_more_than_was_accepted_is_an_exception_that_cannot_be_waived()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, accepted: 6, rejected: 2);
        var invoice = await w.InvoiceAsync(order.Id, 8, 2_850m);
        Assert.Equal(InvoiceStatus.Exception, invoice.Status);
        Assert.Contains(invoice.MatchResults, r => r is { Check: MatchCheck.Quantity, Passed: false, Expected: 6, Actual: 8 });
        var waive = await w.FinanceOfficer.FailPostAsync($"/invoices/{invoice.Id}/resolve-exception",
            new ResolveExceptionRequest(ExceptionResolution.AcceptVariance, "The rest will arrive soon.", invoice.RowVersion), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("invoice.variance_blocked", waive.Code);
    }

    [Fact]
    public async Task A_price_mismatch_blocks_payment_until_the_supplier_corrects_it()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        var invoice = await w.InvoiceAsync(order.Id, 10, 2_900m, number: "INV-77");
        Assert.Equal(InvoiceStatus.Exception, invoice.Status);
        await w.FinanceOfficer.FailPostAsync($"/payments/{invoice.Id}/record", Flow.Payment(100, invoice.RowVersion), HttpStatusCode.Conflict);
        var waive = await w.FinanceOfficer.FailPostAsync($"/invoices/{invoice.Id}/resolve-exception",
            new ResolveExceptionRequest(ExceptionResolution.AcceptVariance, "Agreed by phone with the supplier.", invoice.RowVersion), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("invoice.variance_blocked", waive.Code);

        await w.FinanceOfficer.PostAsync<InvoiceDto>($"/invoices/{invoice.Id}/resolve-exception",
            new ResolveExceptionRequest(ExceptionResolution.RequestCorrection, "The agreed price is RM 2,850.", invoice.RowVersion));
        var mine = await w.SupplierUsers[1].GetAsync<InvoiceDto>($"/invoices/{invoice.Id}");
        mine = await w.SupplierUsers[1].PutAsync<InvoiceDto>($"/invoices/{invoice.Id}", Flow.Bill(order.Id, 10, 2_850m, number: "INV-77") with { RowVersion = mine.RowVersion });
        mine = await w.SupplierUsers[1].PostAsync<InvoiceDto>($"/invoices/{invoice.Id}/submit", new VersionedRequest(mine.RowVersion));
        Assert.Equal(InvoiceStatus.PendingPaymentApproval, mine.Status);
    }

    [Fact]
    public async Task A_lower_price_can_be_accepted_with_a_documented_review()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        var invoice = await w.InvoiceAsync(order.Id, 10, 2_800m);
        Assert.Equal(InvoiceStatus.Exception, invoice.Status);
        await w.FinanceOfficer.FailPostAsync($"/invoices/{invoice.Id}/resolve-exception", new ResolveExceptionRequest(ExceptionResolution.AcceptVariance, "", invoice.RowVersion), HttpStatusCode.BadRequest);
        var accepted = await w.FinanceOfficer.PostAsync<InvoiceDto>($"/invoices/{invoice.Id}/resolve-exception",
            new ResolveExceptionRequest(ExceptionResolution.AcceptVariance, "Supplier gave a goodwill discount.", invoice.RowVersion));
        Assert.Equal((InvoiceStatus.PendingPaymentApproval, "Supplier gave a goodwill discount."), (accepted.Status, accepted.VarianceAcceptedReason));
    }

    [Fact]
    public async Task Invoice_numbers_are_unique_per_supplier_whatever_the_punctuation()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        await w.InvoiceAsync(order.Id, 4, 2_850m, number: "INV-2026/001");
        var duplicate = await w.SupplierUsers[1].FailPostAsync("/invoices", Flow.Bill(order.Id, 4, 2_850m, number: "inv 2026-001"), HttpStatusCode.Conflict);
        Assert.Equal("invoice.duplicate_number", duplicate.Code);
    }

    [Fact]
    public async Task Concurrent_invoices_cannot_bill_the_same_receipt_twice()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        var drafts = new List<InvoiceDto>();
        for (var i = 0; i < 4; i++) drafts.Add(await w.SupplierUsers[1].PostAsync<InvoiceDto>("/invoices", Flow.Bill(order.Id, 6, 2_850m)));
        await Task.WhenAll(drafts.Select(d => w.SupplierUsers[1].PostAsync<InvoiceDto>($"/invoices/{d.Id}/submit", new VersionedRequest(d.RowVersion))));
        var statuses = await TestHost.Instance.DbAsync(db => db.Invoices.Where(i => i.PurchaseOrderId == order.Id).Select(i => i.Status).ToListAsync());
        Assert.Equal(1, statuses.Count(s => s == InvoiceStatus.PendingPaymentApproval));
        Assert.Equal(3, statuses.Count(s => s == InvoiceStatus.Exception));
    }

    [Fact]
    public async Task Partial_invoices_with_tax_and_shipping_settle_to_the_exact_order_total()
    {
        var w = await World.CreateAsync(budget: 10_000m);
        var order = await w.IssuedOrderAsync(quantity: 3, estimate: 200m, price: 33.35m, tax: 6m, shipping: 12.50m);
        await w.ReceiveAsync(order.Id, 3);
        for (var i = 0; i < 3; i++)
        {
            var next = await w.SupplierUsers[1].GetAsync<BillingProposal>($"/invoices/proposal?purchaseOrderId={order.Id}");
            var line = next.Lines.Single();
            var last = i == 2;
            var invoice = await w.ApprovedInvoiceAsync(order.Id, 1, line.UnitPrice, line.TaxRate, i == 0 ? next.ShippingRemaining : 0, last ? next.RoundingAdjustment : 0);
            Assert.Equal(InvoiceStatus.ApprovedForPayment, invoice.Status);
            await w.PayAsync(invoice);
        }
        var paid = await w.OrderAsync(order.Id);
        Assert.InRange(paid.OutstandingCommitment!.Value, 0m, 0.02m);
        var closed = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/close", new CloseOrderRequest(false, null, paid.RowVersion));
        Assert.Equal(PurchaseOrderStatus.Closed, closed.Status);
        await w.AssertBudgetAsync(available: 10_000m - paid.PaidAmount, spent: paid.PaidAmount);
    }

    [Fact]
    public async Task Suppliers_cannot_bill_or_see_someone_elses_order()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        await w.SupplierUsers[0].FailPostAsync("/invoices", Flow.Bill(order.Id, 1, 2_850m), HttpStatusCode.NotFound);
        var invoice = await w.InvoiceAsync(order.Id, 1, 2_850m);
        await w.SupplierUsers[0].FailGetAsync($"/invoices/{invoice.Id}", HttpStatusCode.NotFound);
    }
}

public sealed class PaymentTests
{
    [Fact]
    public async Task The_full_cycle_ends_with_the_expected_budget()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 6);
        await w.ReceiveAsync(order.Id, 4);
        var invoice = await w.ApprovedInvoiceAsync(order.Id, 10, 2_850m);
        var paid = await w.PayAsync(invoice);
        Assert.Equal((InvoiceStatus.Paid, 0m), (paid.Status, paid.OutstandingAmount));
        var received = await w.OrderAsync(order.Id);
        await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/close", new CloseOrderRequest(false, null, received.RowVersion));
        await w.AssertBudgetAsync(available: 71_500m, spent: 28_500m);
    }

    [Fact]
    public async Task Partial_payments_add_up_and_excess_is_refused()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        var invoice = await w.ApprovedInvoiceAsync(order.Id, 10, 2_850m);
        var partial = await w.PayAsync(invoice, 10_000m);
        Assert.Equal((InvoiceStatus.PartiallyPaid, 18_500m), (partial.Status, partial.OutstandingAmount));
        await w.AssertBudgetAsync(available: 71_500m, committed: 18_500m, spent: 10_000m);
        Assert.Equal("payment.exceeds_outstanding",
            (await w.FinanceOfficer.FailPostAsync($"/payments/{invoice.Id}/record", Flow.Payment(18_500.01m, partial.RowVersion), HttpStatusCode.UnprocessableEntity)).Code);
        Assert.Equal(InvoiceStatus.Paid, (await w.PayAsync(partial)).Status);
        await w.AssertBudgetAsync(available: 71_500m, spent: 28_500m);
    }

    [Fact]
    public async Task Recording_is_idempotent_and_references_are_unique()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        var invoice = await w.ApprovedInvoiceAsync(order.Id, 10, 2_850m);
        var key = Guid.NewGuid().ToString();
        var request = Flow.Payment(5_000m, invoice.RowVersion);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => w.FinanceOfficer.PostAsync<InvoiceDto>($"/payments/{invoice.Id}/record", request, key)));
        Assert.All(results, r => Assert.Single(r.Payments));
        await w.AssertBudgetAsync(available: 71_500m, committed: 23_500m, spent: 5_000m);
        Assert.Equal("idempotency.key_reused",
            (await w.FinanceOfficer.FailPostAsync($"/payments/{invoice.Id}/record", request with { Amount = 6_000m }, HttpStatusCode.Conflict, key)).Code);
        var again = await w.FinanceOfficer.GetAsync<InvoiceDto>($"/invoices/{invoice.Id}");
        Assert.Equal("payment.duplicate_reference",
            (await w.FinanceOfficer.FailPostAsync($"/payments/{invoice.Id}/record", Flow.Payment(1m, again.RowVersion, request.ExternalReference), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task Approver_and_recorder_are_different_people_even_with_both_roles()
    {
        var w = await World.CreateAsync();
        await TestHost.Instance.DbAsync(async db =>
        {
            var officer = await db.Roles.SingleAsync(r => r.Name == Domain.Security.Roles.FinanceOfficer);
            db.UserRoles.Add(new() { UserId = w.FinanceManager.Id, RoleId = officer.Id });
            return await db.SaveChangesAsync();
        });
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        var invoice = await w.InvoiceAsync(order.Id, 10, 2_850m);
        await w.FinanceOfficer.FailPostAsync($"/payments/{invoice.Id}/record", Flow.Payment(1m, invoice.RowVersion), HttpStatusCode.Conflict);
        var approval = await w.FinanceManager.PendingAsync(invoice.Id);
        await w.FinanceOfficer.FailPostAsync($"/approvals/{approval.Id}/approve", new DecisionRequest(approval.RowVersion, null), HttpStatusCode.Forbidden);
        await w.FinanceManager.DecideAsync(invoice.Id, "approve");
        invoice = await w.FinanceOfficer.GetAsync<InvoiceDto>($"/invoices/{invoice.Id}");
        Assert.Equal("payment.separation_of_duties",
            (await w.FinanceManager.FailPostAsync($"/payments/{invoice.Id}/record", Flow.Payment(1m, invoice.RowVersion), HttpStatusCode.Forbidden)).Code);
        await w.PayAsync(invoice);
    }

    [Fact]
    public async Task An_order_closes_only_when_settled_and_short_close_releases_the_rest()
    {
        var w = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 6);
        var current = await w.OrderAsync(order.Id);
        Assert.Equal("po.not_fulfilled", await CloseFailsAsync(false, null));
        Assert.Equal("po.not_invoiced", await CloseFailsAsync(true, "Supplier has discontinued the model."));
        var invoice = await w.ApprovedInvoiceAsync(order.Id, 6, 2_850m);
        Assert.Equal("po.invoices_open", await CloseFailsAsync(true, "Supplier has discontinued the model."));
        await w.PayAsync(invoice);
        await w.AssertBudgetAsync(available: 71_500m, committed: 11_400m, spent: 17_100m);

        current = await w.OrderAsync(order.Id);
        foreach (var actor in new[] { w.Employee, w.Manager, w.FinanceOfficer, w.FinanceManager, w.Receiver, w.Auditor, w.Admin, w.SupplierUsers[1] })
            await actor.FailPostAsync($"/purchase-orders/{order.Id}/close", new CloseOrderRequest(true, "Supplier has discontinued the model.", current.RowVersion), HttpStatusCode.Forbidden);
        await w.AssertBudgetAsync(available: 71_500m, committed: 11_400m, spent: 17_100m);
        var closed = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/close", new CloseOrderRequest(true, "Supplier has discontinued the model.", current.RowVersion));
        Assert.Equal((PurchaseOrderStatus.Closed, true), (closed.Status, closed.IsShortClosed));
        await w.AssertBudgetAsync(available: 82_900m, spent: 17_100m);
        await w.Receiver.FailPostAsync("/goods-receipts", Flow.Delivery(order.Id, 1), HttpStatusCode.Conflict);

        async Task<string> CloseFailsAsync(bool shortClose, string? reason)
        {
            current = await w.OrderAsync(order.Id);
            return (await w.Procurement.FailPostAsync($"/purchase-orders/{order.Id}/close", new CloseOrderRequest(shortClose, reason, current.RowVersion), HttpStatusCode.UnprocessableEntity)).Code;
        }
    }
}
