using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Invoicing;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Application.Receiving;
using ProcureFlow.Application.Requisitions;
using ProcureFlow.Application.Sourcing;
using ProcureFlow.Domain.Approvals;

namespace ProcureFlow.IntegrationTests.Support;

/// <summary>Drives the workflow through the API, one readable step at a time.</summary>
public static class Flow
{
    public static SaveRequisitionRequest Request(this World w, decimal quantity = 10, decimal price = 3_000m, decimal tax = 0, byte[]? version = null, string title = "Laptops") =>
        new(title, w.Department.Id, w.CostCentre.Id, w.Category.Id, World.Today.AddDays(30), "Replacement for devices past their support date.",
            [new SaveRequisitionLine("Business laptop", "16 GB RAM", quantity, w.Unit.Id, price, tax)], version);

    public static Task<RequisitionDto> DraftAsync(this World w, decimal quantity = 10, decimal price = 3_000m, decimal tax = 0) =>
        w.Employee.PostAsync<RequisitionDto>("/requisitions", w.Request(quantity, price, tax));

    public static async Task<RequisitionDto> SubmittedAsync(this World w, decimal quantity = 10, decimal price = 3_000m, decimal tax = 0)
    {
        var draft = await w.DraftAsync(quantity, price, tax);
        return await w.Employee.PostAsync<RequisitionDto>($"/requisitions/{draft.Id}/submit", new VersionedRequest(draft.RowVersion));
    }

    public static async Task<ApprovalDetail> DecideAsync(this Actor actor, Guid documentId, string decision, string? reason = null)
    {
        var approval = await actor.PendingAsync(documentId);
        return await actor.PostAsync<ApprovalDetail>($"/approvals/{approval.Id}/{decision}", new DecisionRequest(approval.RowVersion, reason));
    }

    public static async Task<ApprovalDetail> PendingAsync(this Actor actor, Guid documentId)
    {
        var item = (await actor.GetAsync<PagedResult<ApprovalListItem>>("/approvals/inbox?pageSize=100&sort=-createdAt")).Items.FirstOrDefault(a => a.DocumentId == documentId);
        Assert.NotNull(item);
        return await actor.GetAsync<ApprovalDetail>($"/approvals/{item.Id}");
    }

    public static async Task<RequisitionDto> ApprovedAsync(this World w, decimal quantity = 10, decimal price = 3_000m, decimal tax = 0)
    {
        var submitted = await w.SubmittedAsync(quantity, price, tax);
        await w.Manager.DecideAsync(submitted.Id, "approve");
        await w.FinanceOfficer.DecideAsync(submitted.Id, "approve");
        return await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}");
    }

    public static async Task<RfqDto> PublishedAsync(this World w, Guid requisitionId)
    {
        var rfq = await w.Procurement.PostAsync<RfqDto>("/rfqs", new CreateRfqRequest(requisitionId));
        rfq = await w.Procurement.PutAsync<RfqDto>($"/rfqs/{rfq.Id}", new UpdateRfqRequest(rfq.Title, "Deliver to the main store.", DateTimeOffset.UtcNow.AddDays(7), null,
            [.. w.Suppliers.Select(s => s.Id)], rfq.RowVersion));
        return await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/publish", new VersionedRequest(rfq.RowVersion));
    }

    public static SubmitQuoteRequest Quote(this RfqDto rfq, decimal unitPrice, decimal tax = 0, decimal shipping = 0, int days = 14) =>
        new(shipping, days, 24, 30, World.Today.AddDays(60), "Standard terms", [.. rfq.Lines.Select(l => new SubmitQuoteLine(l.Id, unitPrice, tax))]);

    public static Task<PortalInvitation> QuoteAsync(this Actor supplier, RfqDto rfq, decimal unitPrice, decimal tax = 0, decimal shipping = 0, int days = 14) =>
        supplier.PostAsync<PortalInvitation>($"/portal/invitations/{rfq.Id}/quote", rfq.Quote(unitPrice, tax, shipping, days));

    /// <summary>Three quotes, scored, with the second supplier's selected and waiting for approval.</summary>
    public static async Task<RfqDto> ProposedAsync(this World w, Guid requisitionId, decimal unitPrice, decimal tax = 0, decimal shipping = 0)
    {
        var rfq = await w.PublishedAsync(requisitionId);
        await w.SupplierUsers[0].QuoteAsync(rfq, unitPrice + 100, tax, shipping, 21);
        await w.SupplierUsers[1].QuoteAsync(rfq, unitPrice, tax, shipping);
        await w.SupplierUsers[2].QuoteAsync(rfq, unitPrice + 150, tax, shipping, 7);
        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        rfq = await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/close", new ReasonRequest(rfq.RowVersion, "All suppliers have responded."));
        var comparison = await w.Procurement.PostAsync<RfqComparison>($"/rfqs/{rfq.Id}/evaluate", new EvaluateRequest(null, rfq.RowVersion));
        rfq = await w.Procurement.GetAsync<RfqDto>($"/rfqs/{rfq.Id}");
        var winner = comparison.Quotes.Single(q => q.SupplierId == w.Suppliers[1].Id);
        return await w.Procurement.PostAsync<RfqDto>($"/rfqs/{rfq.Id}/award", new AwardRequest(winner.QuotationId, "Best overall score and lowest price.", rfq.RowVersion));
    }

    public static async Task<OrderDto> DraftOrderAsync(this World w, decimal quantity = 10, decimal estimate = 3_000m, decimal price = 2_850m, decimal tax = 0, decimal shipping = 0)
    {
        var requisition = await w.ApprovedAsync(quantity, estimate, tax);
        var rfq = await w.ProposedAsync(requisition.Id, price, tax, shipping);
        await w.Manager.DecideAsync(rfq.Awards.Single().Id, "approve");
        return await w.Procurement.PostAsync<OrderDto>("/purchase-orders", new CreateOrderRequest(rfq.Id, null, null, null));
    }

    public static async Task<OrderDto> ApprovedOrderAsync(this World w, decimal quantity = 10, decimal estimate = 3_000m, decimal price = 2_850m, decimal tax = 0, decimal shipping = 0)
    {
        var order = await w.DraftOrderAsync(quantity, estimate, price, tax, shipping);
        await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/submit", new VersionedRequest(order.RowVersion));
        await w.FinanceOfficer.DecideAsync(order.Id, "approve");
        return await w.OrderAsync(order.Id);
    }

    public static async Task<OrderDto> IssuedOrderAsync(this World w, decimal quantity = 10, decimal estimate = 3_000m, decimal price = 2_850m, decimal tax = 0, decimal shipping = 0)
    {
        var order = await w.ApprovedOrderAsync(quantity, estimate, price, tax, shipping);
        order = await w.Procurement.PostAsync<OrderDto>($"/purchase-orders/{order.Id}/issue", new VersionedRequest(order.RowVersion));
        await w.SupplierUsers[1].PostAsync<OrderDto>($"/purchase-orders/{order.Id}/acknowledge", new VersionedRequest(order.RowVersion));
        return await w.OrderAsync(order.Id);
    }

    public static Task<OrderDto> OrderAsync(this World w, Guid id) => w.Procurement.GetAsync<OrderDto>($"/purchase-orders/{id}");

    public static SaveReceiptRequest Delivery(Guid orderId, decimal accepted, decimal rejected = 0) =>
        new(orderId, World.Today, "DN-1", null, [new SaveReceiptLine(1, accepted, rejected, rejected > 0 ? "Damaged in transit" : null)], null);

    public static async Task<ReceiptDto> ReceiveAsync(this World w, Guid orderId, decimal accepted, decimal rejected = 0)
    {
        var draft = await w.Receiver.PostAsync<ReceiptDto>("/goods-receipts", Delivery(orderId, accepted, rejected));
        return await w.Receiver.PostAsync<ReceiptDto>($"/goods-receipts/{draft.Id}/post", new VersionedRequest(draft.RowVersion));
    }

    public static SaveInvoiceRequest Bill(Guid orderId, decimal quantity, decimal price, decimal tax = 0, decimal shipping = 0, string? number = null, decimal rounding = 0) =>
        new(orderId, number ?? "INV-" + Guid.NewGuid().ToString("N")[..12], World.Today, shipping, rounding, [new SaveInvoiceLine(1, quantity, price, tax)], null);

    public static async Task<InvoiceDto> InvoiceAsync(this World w, Guid orderId, decimal quantity, decimal price, decimal tax = 0, decimal shipping = 0, string? number = null, decimal rounding = 0)
    {
        var draft = await w.SupplierUsers[1].PostAsync<InvoiceDto>("/invoices", Bill(orderId, quantity, price, tax, shipping, number, rounding));
        await w.SupplierUsers[1].PostAsync<InvoiceDto>($"/invoices/{draft.Id}/submit", new VersionedRequest(draft.RowVersion));
        return await w.FinanceOfficer.GetAsync<InvoiceDto>($"/invoices/{draft.Id}");
    }

    public static async Task<InvoiceDto> ApprovedInvoiceAsync(this World w, Guid orderId, decimal quantity, decimal price, decimal tax = 0, decimal shipping = 0, decimal rounding = 0)
    {
        var invoice = await w.InvoiceAsync(orderId, quantity, price, tax, shipping, null, rounding);
        await w.FinanceManager.DecideAsync(invoice.Id, "approve");
        return await w.FinanceOfficer.GetAsync<InvoiceDto>($"/invoices/{invoice.Id}");
    }

    public static RecordPaymentRequest Payment(decimal amount, byte[] version, string? reference = null) =>
        new(amount, World.Today, "Bank transfer", reference ?? "TRX-" + Guid.NewGuid().ToString("N")[..12], null, version);

    public static Task<InvoiceDto> PayAsync(this World w, InvoiceDto invoice, decimal? amount = null) =>
        w.FinanceOfficer.PostAsync<InvoiceDto>($"/payments/{invoice.Id}/record", Payment(amount ?? invoice.OutstandingAmount, invoice.RowVersion));
}
