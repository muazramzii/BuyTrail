using ProcureFlow.Api.Security;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Budgets;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Invoicing;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Application.Receiving;
using ProcureFlow.Application.Requisitions;
using ProcureFlow.Application.Sourcing;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Infrastructure.Pdf;

namespace ProcureFlow.Api.Endpoints;

/// <summary>The procure-to-pay documents, in workflow order. Every transition is its own command.</summary>
public static class PurchasingEndpoints
{
    public static void MapPurchasing(this IEndpointRouteBuilder api)
    {
        MapRequisitions(api.MapGroup("/requisitions").WithTags("Requisitions"));
        MapApprovals(api.MapGroup("/approvals").WithTags("Approvals"));
        MapBudgets(api.MapGroup("/budgets").WithTags("Budgets"));
        MapRfqs(api.MapGroup("/rfqs").WithTags("RFQs"));
        MapPortal(api.MapGroup("/portal/invitations").WithTags("Supplier portal"));
        MapOrders(api.MapGroup("/purchase-orders").WithTags("Purchase orders"));
        MapReceipts(api.MapGroup("/goods-receipts").WithTags("Goods receipts"));
        MapInvoices(api.MapGroup("/invoices").WithTags("Invoices"));
        MapPayments(api.MapGroup("/payments").WithTags("Payments"));
    }

    private static void MapRequisitions(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, bool? mine, Guid? categoryId, bool? sourceable, RequisitionService s, CancellationToken ct) =>
            s.ListAsync(list, mine ?? false, categoryId, sourceable ?? false, ct)).Requires(Permissions.RequisitionsView);
        g.MapGet("/{id:guid}", (Guid id, RequisitionService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.RequisitionsView);
        g.MapGet("/{id:guid}/history", (Guid id, RequisitionService s, CancellationToken ct) => s.HistoryAsync(id, ct)).Requires(Permissions.RequisitionsView);
        g.MapPost("/", async (SaveRequisitionRequest r, RequisitionService s, CancellationToken ct) => Created("requisitions", await s.CreateAsync(r, ct), d => d.Id)).Requires(Permissions.RequisitionsCreate);
        g.MapPut("/{id:guid}", (Guid id, SaveRequisitionRequest r, RequisitionService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.RequisitionsCreate);
        g.MapPost("/{id:guid}/submit", (Guid id, VersionedRequest r, RequisitionService s, CancellationToken ct) => s.SubmitAsync(id, r, ct)).Requires(Permissions.RequisitionsCreate).NeedsIdempotencyKey();
        g.MapPost("/{id:guid}/cancel", (Guid id, ReasonRequest r, RequisitionService s, CancellationToken ct) => s.CancelAsync(id, r, ct)).Requires(Permissions.RequisitionsView);
    }

    private static void MapApprovals(RouteGroupBuilder g)
    {
        g.MapGet("/inbox", ([AsParameters] ListQuery list, string? type, ApprovalService s, CancellationToken ct) => s.InboxAsync(list, type, ct)).Requires(Permissions.ApprovalsDecide);
        g.MapGet("/{id:guid}", (Guid id, ApprovalService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.ApprovalsDecide);
        g.MapPost("/{id:guid}/approve", (Guid id, DecisionRequest r, ApprovalService s, CancellationToken ct) => s.DecideAsync(id, ApprovalDecisionKind.Approve, r, ct)).Requires(Permissions.ApprovalsDecide);
        g.MapPost("/{id:guid}/reject", (Guid id, DecisionRequest r, ApprovalService s, CancellationToken ct) => s.DecideAsync(id, ApprovalDecisionKind.Reject, r, ct)).Requires(Permissions.ApprovalsDecide);
        g.MapPost("/{id:guid}/return", (Guid id, DecisionRequest r, ApprovalService s, CancellationToken ct) => s.DecideAsync(id, ApprovalDecisionKind.Return, r, ct)).Requires(Permissions.ApprovalsDecide);
    }

    private static void MapBudgets(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, int? fiscalYear, Guid? categoryId, BudgetService s, CancellationToken ct) => s.ListAsync(list, fiscalYear, categoryId, ct)).Requires(Permissions.BudgetsView);
        g.MapGet("/{id:guid}", (Guid id, BudgetService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.BudgetsView);
        g.MapGet("/{id:guid}/ledger", (Guid id, [AsParameters] ListQuery list, BudgetService s, CancellationToken ct) => s.LedgerAsync(id, list, ct)).Requires(Permissions.BudgetsView);
        g.MapPost("/", async (SaveBudgetRequest r, BudgetService s, CancellationToken ct) => Created("budgets", await s.CreateAsync(r, ct), d => d.Id)).Requires(Permissions.BudgetsManage);
        g.MapPut("/{id:guid}", (Guid id, SaveBudgetRequest r, BudgetService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.BudgetsManage);
    }

    private static void MapRfqs(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, RfqService s, CancellationToken ct) => s.ListAsync(list, ct)).Requires(Permissions.RfqsView);
        g.MapGet("/{id:guid}", (Guid id, RfqService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.RfqsView);
        g.MapGet("/{id:guid}/history", (Guid id, RfqService s, CancellationToken ct) => s.HistoryAsync(id, ct)).Requires(Permissions.RfqsView);
        g.MapGet("/{id:guid}/quotations", (Guid id, RfqService s, CancellationToken ct) => s.CompareAsync(id, ct)).Requires(Permissions.RfqsView);
        g.MapPost("/", async (CreateRfqRequest r, RfqService s, CancellationToken ct) => Created("rfqs", await s.CreateAsync(r, ct), d => d.Id)).Requires(Permissions.RfqsManage);
        g.MapPut("/{id:guid}", (Guid id, UpdateRfqRequest r, RfqService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.RfqsManage);
        g.MapPost("/{id:guid}/publish", (Guid id, VersionedRequest r, RfqService s, CancellationToken ct) => s.PublishAsync(id, r, ct)).Requires(Permissions.RfqsManage);
        g.MapPost("/{id:guid}/close", (Guid id, ReasonRequest r, RfqService s, CancellationToken ct) => s.CloseAsync(id, r, ct)).Requires(Permissions.RfqsManage);
        g.MapPost("/{id:guid}/cancel", (Guid id, ReasonRequest r, RfqService s, CancellationToken ct) => s.CancelAsync(id, r, ct)).Requires(Permissions.RfqsManage);
        g.MapPost("/{id:guid}/evaluate", (Guid id, EvaluateRequest r, RfqService s, CancellationToken ct) => s.EvaluateAsync(id, r, ct)).Requires(Permissions.RfqsManage);
        g.MapPost("/{id:guid}/award", (Guid id, AwardRequest r, RfqService s, CancellationToken ct) => s.AwardAsync(id, r, ct)).Requires(Permissions.RfqsManage).NeedsIdempotencyKey();
    }

    private static void MapPortal(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, PortalService s, CancellationToken ct) => s.ListAsync(list, ct)).Requires(Permissions.QuotationsSubmit);
        g.MapGet("/{rfqId:guid}", (Guid rfqId, PortalService s, CancellationToken ct) => s.GetAsync(rfqId, ct)).Requires(Permissions.QuotationsSubmit);
        g.MapPost("/{rfqId:guid}/quote", (Guid rfqId, SubmitQuoteRequest r, PortalService s, CancellationToken ct) => s.SubmitQuoteAsync(rfqId, r, ct)).Requires(Permissions.QuotationsSubmit).NeedsIdempotencyKey();
        g.MapPost("/{rfqId:guid}/decline", (Guid rfqId, PortalService s, CancellationToken ct) => s.DeclineAsync(rfqId, ct)).Requires(Permissions.QuotationsSubmit);
    }

    private static void MapOrders(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, Guid? supplierId, PurchaseOrderService s, CancellationToken ct) => s.ListAsync(list, supplierId, ct)).Requires(Permissions.OrdersView);
        g.MapGet("/{id:guid}", (Guid id, PurchaseOrderService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.OrdersView);
        g.MapGet("/{id:guid}/history", (Guid id, PurchaseOrderService s, CancellationToken ct) => s.HistoryAsync(id, ct)).Requires(Permissions.OrdersView);
        g.MapGet("/{id:guid}/pdf", async (Guid id, int? version, PurchaseOrderService s, IConfiguration configuration, CancellationToken ct) =>
        {
            var order = await s.GetAsync(id, ct);
            var selected = version is null ? order.Current : order.Versions.FirstOrDefault(v => v.VersionNo == version) ?? throw Fail.NotFound("Order version");
            var pdf = PurchaseOrderPdf.Render(order, selected, configuration["Company:Name"] ?? "ProcureFlow");
            return Results.File(pdf, "application/pdf", $"{order.Reference}-v{selected.VersionNo}.pdf");
        }).Requires(Permissions.OrdersView);
        g.MapPost("/", async (CreateOrderRequest r, PurchaseOrderService s, CancellationToken ct) => Created("purchase-orders", await s.CreateAsync(r, ct), d => d.Id)).Requires(Permissions.OrdersManage);
        g.MapPut("/{id:guid}", (Guid id, UpdateOrderRequest r, PurchaseOrderService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.OrdersManage);
        g.MapPost("/{id:guid}/submit", (Guid id, VersionedRequest r, PurchaseOrderService s, CancellationToken ct) => s.SubmitAsync(id, r, ct)).Requires(Permissions.OrdersManage).NeedsIdempotencyKey();
        g.MapPost("/{id:guid}/issue", (Guid id, VersionedRequest r, PurchaseOrderService s, CancellationToken ct) => s.IssueAsync(id, r, ct)).Requires(Permissions.OrdersManage).NeedsIdempotencyKey();
        g.MapPost("/{id:guid}/amend", (Guid id, AmendOrderRequest r, PurchaseOrderService s, CancellationToken ct) => s.AmendAsync(id, r, ct)).Requires(Permissions.OrdersManage);
        g.MapPost("/{id:guid}/close", (Guid id, CloseOrderRequest r, PurchaseOrderService s, CancellationToken ct) => s.CloseAsync(id, r, ct)).Requires(Permissions.OrdersManage);
        g.MapPost("/{id:guid}/cancel", (Guid id, CancelOrderRequest r, PurchaseOrderService s, CancellationToken ct) => s.CancelAsync(id, r, ct)).Requires(Permissions.OrdersManage);
        g.MapPost("/{id:guid}/acknowledge", (Guid id, VersionedRequest r, PurchaseOrderService s, CancellationToken ct) => s.AcknowledgeAsync(id, r, ct)).Requires(Permissions.OrdersRespond);
        g.MapPost("/{id:guid}/decline", (Guid id, ReasonRequest r, PurchaseOrderService s, CancellationToken ct) => s.DeclineAsync(id, r, ct)).Requires(Permissions.OrdersRespond);
    }

    private static void MapReceipts(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, GoodsReceiptService s, CancellationToken ct) => s.ListAsync(list, ct)).Requires(Permissions.ReceiptsView);
        g.MapGet("/{id:guid}", (Guid id, GoodsReceiptService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.ReceiptsView);
        g.MapGet("/{id:guid}/history", (Guid id, GoodsReceiptService s, CancellationToken ct) => s.HistoryAsync(id, ct)).Requires(Permissions.ReceiptsView);
        g.MapPost("/", async (SaveReceiptRequest r, GoodsReceiptService s, CancellationToken ct) => Created("goods-receipts", await s.CreateAsync(r, ct), d => d.Id)).Requires(Permissions.ReceiptsManage);
        g.MapPut("/{id:guid}", (Guid id, SaveReceiptRequest r, GoodsReceiptService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.ReceiptsManage);
        g.MapPost("/{id:guid}/post", (Guid id, VersionedRequest r, GoodsReceiptService s, CancellationToken ct) => s.PostAsync(id, r, ct)).Requires(Permissions.ReceiptsManage).NeedsIdempotencyKey();
        g.MapPost("/{id:guid}/reverse", (Guid id, ReasonRequest r, GoodsReceiptService s, CancellationToken ct) => s.ReverseAsync(id, r, ct)).Requires(Permissions.ReceiptsReverse).NeedsIdempotencyKey();
    }

    private static void MapInvoices(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, Guid? purchaseOrderId, InvoiceService s, CancellationToken ct) => s.ListAsync(list, purchaseOrderId, ct)).Requires(Permissions.InvoicesView);
        g.MapGet("/proposal", (Guid purchaseOrderId, InvoiceService s, CancellationToken ct) => s.ProposeAsync(purchaseOrderId, ct)).Requires(Permissions.InvoicesSubmit);
        g.MapGet("/{id:guid}", (Guid id, InvoiceService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.InvoicesView);
        g.MapGet("/{id:guid}/history", (Guid id, InvoiceService s, CancellationToken ct) => s.HistoryAsync(id, ct)).Requires(Permissions.InvoicesView);
        g.MapPost("/", async (SaveInvoiceRequest r, InvoiceService s, CancellationToken ct) => Created("invoices", await s.CreateAsync(r, ct), d => d.Id)).Requires(Permissions.InvoicesSubmit);
        g.MapPut("/{id:guid}", (Guid id, SaveInvoiceRequest r, InvoiceService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.InvoicesSubmit);
        g.MapPost("/{id:guid}/submit", (Guid id, VersionedRequest r, InvoiceService s, CancellationToken ct) => s.SubmitAsync(id, r, ct)).Requires(Permissions.InvoicesSubmit).NeedsIdempotencyKey();
        g.MapPost("/{id:guid}/match", (Guid id, VersionedRequest r, InvoiceService s, CancellationToken ct) => s.RematchAsync(id, r, ct)).Requires(Permissions.InvoicesReview);
        g.MapPost("/{id:guid}/resolve-exception", (Guid id, ResolveExceptionRequest r, InvoiceService s, CancellationToken ct) => s.ResolveAsync(id, r, ct)).Requires(Permissions.InvoicesReview);
    }

    /// <summary>Payments are addressed by invoice. Approval goes through the shared approval resource.</summary>
    private static void MapPayments(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, InvoiceService s, CancellationToken ct) => s.ListPayableAsync(list, ct)).Requires(Permissions.PaymentsView);
        g.MapPost("/{id:guid}/approve", async (Guid id, DecisionRequest r, ApprovalService approvals, InvoiceService s, CancellationToken ct) =>
        {
            var approval = (await approvals.ForDocumentAsync(id, ct)).FirstOrDefault(a => a.Status == ApprovalStatus.Pending) ?? throw Fail.NotFound("Payment approval");
            await approvals.DecideAsync(approval.Id, ApprovalDecisionKind.Approve, r, ct);
            return await s.GetAsync(id, ct);
        }).Requires(Permissions.ApprovalsDecide);
        g.MapPost("/{id:guid}/record", (Guid id, RecordPaymentRequest r, InvoiceService s, CancellationToken ct) => s.RecordPaymentAsync(id, r, ct)).Requires(Permissions.PaymentsRecord).NeedsIdempotencyKey();
    }

    private static IResult Created<T>(string path, T body, Func<T, Guid> id) => Results.Created($"/api/v1/{path}/{id(body)}", body);

    private static RouteHandlerBuilder NeedsIdempotencyKey(this RouteHandlerBuilder builder) =>
        builder.WithDescription("Requires an Idempotency-Key header. A retry with the same key and body returns the first result.");
}
