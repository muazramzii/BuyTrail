using ProcureFlow.Domain.Security;

namespace ProcureFlow.Application.Common;

public static class Permissions
{
    public const string RequisitionsView = "requisitions.view";
    public const string RequisitionsCreate = "requisitions.create";
    public const string ApprovalsDecide = "approvals.decide";
    public const string BudgetsView = "budgets.view";
    public const string BudgetsManage = "budgets.manage";
    public const string SuppliersView = "suppliers.view";
    public const string SuppliersManage = "suppliers.manage";
    public const string RfqsView = "rfqs.view";
    public const string RfqsManage = "rfqs.manage";
    public const string QuotationsSubmit = "quotations.submit";
    public const string OrdersView = "orders.view";
    public const string OrdersManage = "orders.manage";
    public const string OrdersRespond = "orders.respond";
    public const string ReceiptsView = "receipts.view";
    public const string ReceiptsManage = "receipts.manage";
    public const string ReceiptsReverse = "receipts.reverse";
    public const string InvoicesView = "invoices.view";
    public const string InvoicesSubmit = "invoices.submit";
    public const string InvoicesReview = "invoices.review";
    public const string PaymentsView = "payments.view";
    public const string PaymentsRecord = "payments.record";
    public const string ReportsView = "reports.view";
    public const string AuditView = "audit.view";
    public const string AdminManage = "admin.manage";
    public const string LookupsView = "lookups.view";

    /// <summary>For endpoints open to any signed-in user, where the handler limits results to that user.</summary>
    public const string SignedIn = "signed-in";

    private static readonly Dictionary<string, string[]> ByRole = new()
    {
        [Roles.Employee] = [RequisitionsView, RequisitionsCreate, LookupsView],
        [Roles.DepartmentManager] =
            [RequisitionsView, ApprovalsDecide, BudgetsView, RfqsView, OrdersView, ReceiptsView, ReportsView, LookupsView],
        [Roles.FinanceOfficer] =
            [RequisitionsView, ApprovalsDecide, BudgetsView, RfqsView, OrdersView, ReceiptsView, InvoicesView, InvoicesReview,
             PaymentsView, PaymentsRecord, ReportsView, SuppliersView, LookupsView],
        [Roles.ProcurementOfficer] =
            [RequisitionsView, SuppliersView, SuppliersManage, RfqsView, RfqsManage, OrdersView, OrdersManage, ReceiptsView,
             ReceiptsReverse, InvoicesView, ReportsView, LookupsView],
        [Roles.Supplier] = [QuotationsSubmit, OrdersView, OrdersRespond, InvoicesView, InvoicesSubmit, PaymentsView],
        [Roles.ReceivingOfficer] = [OrdersView, ReceiptsView, ReceiptsManage, LookupsView],
        [Roles.FinanceManager] =
            [RequisitionsView, ApprovalsDecide, BudgetsView, RfqsView, OrdersView, ReceiptsView, InvoicesView, PaymentsView, ReportsView,
             SuppliersView, LookupsView],
        [Roles.Auditor] =
            [RequisitionsView, BudgetsView, RfqsView, OrdersView, ReceiptsView, InvoicesView, PaymentsView, ReportsView, AuditView,
             SuppliersView, LookupsView],
        [Roles.Admin] = [AdminManage, BudgetsView, BudgetsManage, SuppliersView, SuppliersManage, LookupsView]
    };

    public static IReadOnlySet<string> For(IEnumerable<string> roles) =>
        roles.SelectMany(r => ByRole.GetValueOrDefault(r, [])).Append(SignedIn).ToHashSet();
}
