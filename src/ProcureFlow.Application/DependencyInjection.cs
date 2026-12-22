using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Budgets;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Identity;
using ProcureFlow.Application.Invoicing;
using ProcureFlow.Application.MasterData;
using ProcureFlow.Application.Platform;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Application.Receiving;
using ProcureFlow.Application.Reporting;
using ProcureFlow.Application.Requisitions;
using ProcureFlow.Application.Sourcing;

namespace ProcureFlow.Application;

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
