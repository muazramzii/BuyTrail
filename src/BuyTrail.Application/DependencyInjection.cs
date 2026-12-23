using Microsoft.Extensions.DependencyInjection;
using BuyTrail.Application.Approvals;
using BuyTrail.Application.Budgets;
using BuyTrail.Application.Common;
using BuyTrail.Application.Identity;
using BuyTrail.Application.Invoicing;
using BuyTrail.Application.MasterData;
using BuyTrail.Application.Platform;
using BuyTrail.Application.Purchasing;
using BuyTrail.Application.Receiving;
using BuyTrail.Application.Reporting;
using BuyTrail.Application.Requisitions;
using BuyTrail.Application.Sourcing;

namespace BuyTrail.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services) => services
        .AddScoped<AuditTrail>().AddScoped<Notifier>().AddScoped<UseCase>()
        .AddScoped<ApprovalWorkflow>().AddScoped<ApprovalService>()
        .AddScoped<IApprovalHandler, RequisitionApprovalHandler>()
        .AddScoped<IApprovalHandler, AwardApprovalHandler>()
        .AddScoped<IApprovalHandler, PurchaseOrderApprovalHandler>()
        .AddScoped<IApprovalHandler, PaymentApprovalHandler>()
        .AddScoped<AuthService>().AddScoped<UserService>().AddScoped<MasterDataService>().AddScoped<SupplierService>()
        .AddScoped<BudgetService>().AddScoped<RequisitionService>().AddScoped<RfqService>().AddScoped<PortalService>()
        .AddScoped<PurchaseOrderService>().AddScoped<GoodsReceiptService>().AddScoped<InvoiceService>()
        .AddScoped<AttachmentService>().AddScoped<NotificationService>().AddScoped<OutboxDispatcher>()
        .AddScoped<HistoryService>().AddScoped<AuditQueryService>().AddScoped<DashboardService>().AddScoped<ReportService>();
}
