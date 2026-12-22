using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Security;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Reporting;

public sealed record Kpi(string Key, string Label, decimal Value, string Format, string Hint, string? Link);
public sealed record MonthlySpend(string Month, decimal Amount);
public sealed record BudgetUtilization(Guid Id, string Department, string Category, decimal Allocated, decimal Reserved, decimal Committed, decimal Spent, decimal Available);
public sealed record DashboardRequest(Guid Id, string Reference, string Title, string Department, string Requester, decimal Total, RequisitionStatus Status, DateTimeOffset CreatedAt);
public sealed record DashboardAction(string Kind, string Title, string Detail, string Link, decimal? Amount, DateTimeOffset? Since);

public sealed record DashboardDto(
    DateOnly From, DateOnly To, int FiscalYear, IReadOnlyList<Kpi> Kpis, IReadOnlyList<MonthlySpend>? Spending,
    IReadOnlyList<BudgetUtilization>? Utilization, IReadOnlyList<DashboardRequest>? RecentRequests, IReadOnlyList<DashboardAction> Actions);

/// <summary>Builds the landing page from live data. Each section appears only for roles allowed to see it.</summary>
public sealed class DashboardService(UseCase uc, ApprovalService approvals)
{
    private const int MaxActions = 8;

    private IAppDbContext Db => uc.Db;
    private ICurrentUser User => uc.User;

    public async Task<DashboardDto> GetAsync(DateOnly? from, DateOnly? to, Guid? departmentId, CancellationToken ct)
    {
        var end = to ?? uc.Today;
        var start = from ?? new DateOnly(end.Year, 1, 1);
        if (start > end) (start, end) = (end, start);
        var year = await Db.FiscalYears.Where(f => f.StartDate <= end && f.EndDate >= end).Select(f => (int?)f.Year).FirstOrDefaultAsync(ct) ?? end.Year;
        var kpis = new List<Kpi>();
        var actions = new List<DashboardAction>();
        IReadOnlyList<MonthlySpend>? spending = null;
        IReadOnlyList<BudgetUtilization>? utilization = null;
        IReadOnlyList<DashboardRequest>? recent = null;

        if (User.SupplierId is not null)
        {
            await AddSupplierAsync(kpis, actions, start, end, ct);
            spending = await SpendingAsync(start, end, null, ct);
            return new DashboardDto(start, end, year, kpis, spending, null, null, actions);
        }

        if (User.Can(Permissions.ApprovalsDecide))
        {
            var inbox = approvals.Actionable().AsNoTracking();
            if (departmentId is not null) inbox = inbox.Where(a => a.DepartmentId == departmentId);
            kpis.Add(new Kpi("pendingApprovals", "Pending approvals", await inbox.CountAsync(ct), "count", "Waiting for your decision", "/approvals"));
            actions.AddRange(await inbox.OrderBy(a => a.CreatedAt).Take(MaxActions)
                .Select(a => new DashboardAction("approval", a.DocumentReference + ": " + a.Title,
                    a.Steps.Where(s => s.Status == ApprovalStepStatus.Pending).Select(s => s.Name).First(), "/approvals?id=" + a.Id, a.Amount,
                    a.Steps.Where(s => s.Status == ApprovalStepStatus.Pending).Select(s => s.ActivatedAt).First())).ToListAsync(ct));
        }
        if (User.Can(Permissions.RequisitionsCreate) && !User.Can(Permissions.ApprovalsDecide)) await AddRequesterAsync(kpis, ct);
        if (User.Can(Permissions.RequisitionsCreate)) await AddReturnedAsync(actions, ct);
        if (User.Can(Permissions.OrdersView))
        {
            var orders = Orders(departmentId);
            var open = await orders.CountAsync(o => o.Status == PurchaseOrderStatus.Issued || o.Status == PurchaseOrderStatus.Acknowledged
                || o.Status == PurchaseOrderStatus.PartiallyReceived || o.Status == PurchaseOrderStatus.Received || o.Status == PurchaseOrderStatus.Declined, ct);
            kpis.Add(new Kpi("openOrders", "Open purchase orders", open, "count", "Issued and not yet closed",
                "/purchase-orders?status=Issued,Acknowledged,PartiallyReceived,Received,Declined"));
        }
        if (User.Can(Permissions.BudgetsView))
        {
            var budgets = Db.BudgetAllocations.AsNoTracking().VisibleTo(User).Where(b => b.FiscalYear == year);
            if (departmentId is not null) budgets = budgets.Where(b => b.DepartmentId == departmentId);
            utilization = await budgets.OrderByDescending(b => b.Allocated == 0 ? 0 : (b.Reserved + b.Committed + b.Spent) / b.Allocated).Take(8)
                .Select(b => new BudgetUtilization(b.Id, b.Department!.Name, b.Category!.Name, b.Allocated, b.Reserved, b.Committed, b.Spent,
                    b.Allocated - b.Reserved - b.Committed - b.Spent)).ToListAsync(ct);
            kpis.Add(new Kpi("committed", "Committed budget", await budgets.SumAsync(b => b.Committed, ct), "money", $"FY{year}, on issued orders", "/budgets"));
        }
        if (User.Can(Permissions.PaymentsView) || User.Is(Roles.DepartmentManager) || User.Is(Roles.ProcurementOfficer))
        {
            spending = await SpendingAsync(start, end, departmentId, ct);
            kpis.Add(new Kpi("spent", "Actual spend", spending.Sum(s => s.Amount), "money", "Payments in the selected period",
                User.Can(Permissions.ReportsView) ? "/reports" : null));
        }
        if (User.Can(Permissions.RfqsManage)) await AddProcurementAsync(kpis, actions, departmentId, ct);
        if (User.Can(Permissions.InvoicesReview)) await AddFinanceAsync(actions, departmentId, ct);
        if (User.Can(Permissions.ReceiptsManage)) await AddReceivingAsync(kpis, actions, ct);
        if (User.Can(Permissions.AdminManage)) await AddAdminAsync(kpis, actions, year, ct);
        if (User.Can(Permissions.RequisitionsView))
        {
            var requests = Db.Requisitions.AsNoTracking().VisibleTo(User).Where(r => r.CreatedAt >= start.StartOfDayUtc() && r.CreatedAt < end.AddDays(1).StartOfDayUtc());
            if (departmentId is not null) requests = requests.Where(r => r.DepartmentId == departmentId);
            recent = await requests.OrderByDescending(r => r.CreatedAt).Take(6)
                .Select(r => new DashboardRequest(r.Id, r.Reference, r.Title, r.Department!.Name,
                    Db.Users.Where(u => u.Id == r.RequesterId).Select(u => u.DisplayName).First(), r.Total, r.Status, r.CreatedAt)).ToListAsync(ct);
        }
        return new DashboardDto(start, end, year, kpis, spending, utilization, recent, [.. actions.OrderBy(a => a.Since ?? DateTimeOffset.MaxValue).Take(MaxActions)]);
    }

    private IQueryable<PurchaseOrder> Orders(Guid? departmentId)
    {
        var orders = Db.PurchaseOrders.AsNoTracking().VisibleTo(User);
        return departmentId is null ? orders : orders.Where(o => o.DepartmentId == departmentId);
    }

    private async Task<IReadOnlyList<MonthlySpend>> SpendingAsync(DateOnly start, DateOnly end, Guid? departmentId, CancellationToken ct)
    {
        var orders = Orders(departmentId);
        var totals = await Db.Payments.AsNoTracking().Where(p => p.PaidOn >= start && p.PaidOn <= end && orders.Any(o => o.Id == p.Invoice!.PurchaseOrderId))
            .GroupBy(p => new { p.PaidOn.Year, p.PaidOn.Month }).Select(g => new { g.Key.Year, g.Key.Month, Amount = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(g => (g.Year, g.Month), g => g.Amount, ct);
        var months = new List<MonthlySpend>();
        for (var m = new DateOnly(start.Year, start.Month, 1); m <= end; m = m.AddMonths(1))
            months.Add(new MonthlySpend($"{m:yyyy-MM}", totals.GetValueOrDefault((m.Year, m.Month))));
        return months;
    }

    private async Task AddRequesterAsync(List<Kpi> kpis, CancellationToken ct)
    {
        var me = User.UserId;
        var mine = Db.Requisitions.Where(r => r.RequesterId == me);
        kpis.Add(new Kpi("myPending", "Requests in approval", await mine.CountAsync(r => r.Status == RequisitionStatus.PendingManager || r.Status == RequisitionStatus.PendingFinance, ct),
            "count", "Waiting for a decision", "/requisitions?status=PendingManager,PendingFinance"));
        kpis.Add(new Kpi("myApproved", "Approved requests", await mine.CountAsync(r => r.Status == RequisitionStatus.Approved, ct), "count", "Raised by you", "/requisitions?status=Approved"));
        kpis.Add(new Kpi("myDrafts", "Drafts", await mine.CountAsync(r => r.Status == RequisitionStatus.Draft, ct), "count", "Not submitted yet", "/requisitions?status=Draft"));
    }

    private async Task AddReturnedAsync(List<DashboardAction> actions, CancellationToken ct)
    {
        var me = User.UserId;
        actions.AddRange(await Db.Requisitions.Where(r => r.RequesterId == me && r.Status == RequisitionStatus.RevisionRequired).OrderBy(r => r.UpdatedAt).Take(MaxActions)
            .Select(r => new DashboardAction("revision", r.Reference + ": " + r.Title, "Changes requested: " + r.StatusReason, "/requisitions/" + r.Id, r.Total, r.UpdatedAt)).ToListAsync(ct));
    }

    private async Task AddProcurementAsync(List<Kpi> kpis, List<DashboardAction> actions, Guid? departmentId, CancellationToken ct)
    {
        var requests = Db.Requisitions.Where(r => r.Status == RequisitionStatus.Approved && r.ReservedAmount > 0
            && !Db.Rfqs.Any(q => q.RequisitionId == r.Id && q.Status != RfqStatus.Cancelled) && (departmentId == null || r.DepartmentId == departmentId));
        var rfqs = Db.Rfqs.Where(r => departmentId == null || r.DepartmentId == departmentId);
        kpis.Add(new Kpi("toSource", "Requests to source", await requests.CountAsync(ct), "count", "Approved, no RFQ yet", "/rfqs/new"));
        kpis.Add(new Kpi("openRfqs", "Open RFQs", await rfqs.CountAsync(r => r.Status == RfqStatus.Open, ct), "count", "Accepting quotations", "/rfqs?status=Open"));
        actions.AddRange(await requests.OrderBy(r => r.ApprovedAt).Take(MaxActions)
            .Select(r => new DashboardAction("source", r.Reference + ": " + r.Title, "Start an RFQ", "/requisitions/" + r.Id, r.Total, r.ApprovedAt)).ToListAsync(ct));
        actions.AddRange(await rfqs.Where(r => r.Status == RfqStatus.Closed).OrderBy(r => r.ClosedAt).Take(MaxActions)
            .Select(r => new DashboardAction("evaluate", r.Reference + ": " + r.Title, "Evaluate quotations", "/rfqs/" + r.Id, null, r.ClosedAt)).ToListAsync(ct));
        actions.AddRange(await rfqs.Where(r => r.Status == RfqStatus.Awarded && !Db.PurchaseOrders.Any(o => o.RfqId == r.Id && o.Status != PurchaseOrderStatus.Cancelled))
            .Take(MaxActions).Select(r => new DashboardAction("order", r.Reference + ": " + r.Title, "Create the purchase order", "/rfqs/" + r.Id, null, r.UpdatedAt)).ToListAsync(ct));
        actions.AddRange(await Orders(departmentId).Where(o => o.Status == PurchaseOrderStatus.Declined
                || (o.Status == PurchaseOrderStatus.PendingApproval && o.Versions.Any(v => v.VersionNo == o.CurrentVersionNo && v.Status == PurchaseOrderVersionStatus.Approved)))
            .Take(MaxActions).Select(o => new DashboardAction("order", o.Reference + ": " + o.Title,
                o.Status == PurchaseOrderStatus.Declined ? "Declined by the supplier" : "Approved, ready to issue", "/purchase-orders/" + o.Id, null, o.UpdatedAt)).ToListAsync(ct));
    }

    private async Task AddFinanceAsync(List<DashboardAction> actions, Guid? departmentId, CancellationToken ct) =>
        actions.AddRange(await Db.Invoices.Where(i => (i.Status == InvoiceStatus.Exception || i.Status == InvoiceStatus.ApprovedForPayment || i.Status == InvoiceStatus.PartiallyPaid)
                && (departmentId == null || i.PurchaseOrder!.DepartmentId == departmentId)).OrderBy(i => i.UpdatedAt).Take(MaxActions)
            .Select(i => new DashboardAction(i.Status == InvoiceStatus.Exception ? "exception" : "payment", i.Reference + ": " + i.Supplier!.Name,
                i.Status == InvoiceStatus.Exception ? "Resolve the invoice exception" : "Record the payment", "/invoices/" + i.Id, i.Total - i.PaidAmount, i.UpdatedAt)).ToListAsync(ct));

    private async Task AddReceivingAsync(List<Kpi> kpis, List<DashboardAction> actions, CancellationToken ct)
    {
        var due = Orders(null).Where(o => o.Status == PurchaseOrderStatus.Issued || o.Status == PurchaseOrderStatus.Acknowledged || o.Status == PurchaseOrderStatus.PartiallyReceived);
        kpis.Add(new Kpi("toReceive", "Deliveries expected", await due.CountAsync(ct), "count", "Orders with goods outstanding", "/receiving/new"));
        actions.AddRange(await due.OrderBy(o => o.IssuedAt).Take(MaxActions)
            .Select(o => new DashboardAction("receive", o.Reference + ": " + o.Title, "Record a delivery from " + o.Supplier!.Name, "/receiving/new?orderId=" + o.Id, null, o.IssuedAt)).ToListAsync(ct));
    }

    private async Task AddAdminAsync(List<Kpi> kpis, List<DashboardAction> actions, int year, CancellationToken ct)
    {
        kpis.Add(new Kpi("activeUsers", "Active users", await Db.Users.CountAsync(u => u.IsActive, ct), "count", "Accounts that can sign in", "/admin/users"));
        kpis.Add(new Kpi("allocated", "Allocated budget", await Db.BudgetAllocations.Where(b => b.FiscalYear == year).SumAsync(b => b.Allocated, ct), "money", $"FY{year}, all departments", "/admin/budgets"));
        actions.AddRange(await Db.Departments.Where(d => d.IsActive && (d.ManagerId == null || d.AlternateApproverId == null)).OrderBy(d => d.Name).Take(MaxActions)
            .Select(d => new DashboardAction("setup", d.Name, d.ManagerId == null ? "No manager assigned" : "No alternate approver assigned", "/admin/departments", null, null)).ToListAsync(ct));
    }

    private async Task AddSupplierAsync(List<Kpi> kpis, List<DashboardAction> actions, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var supplierId = User.SupplierId!.Value;
        var now = uc.Now;
        var invitations = Db.Rfqs.Where(r => r.Status == RfqStatus.Open && r.Deadline >= now
            && r.Invitations.Any(i => i.SupplierId == supplierId && i.Status == InvitationStatus.Invited));
        var orders = Db.PurchaseOrders.VisibleTo(User);
        var invoices = Db.Invoices.VisibleTo(User);
        kpis.Add(new Kpi("invitations", "Open invitations", await invitations.CountAsync(ct), "count", "Waiting for your quotation", "/portal/invitations"));
        kpis.Add(new Kpi("toAcknowledge", "Orders to acknowledge", await orders.CountAsync(o => o.Status == PurchaseOrderStatus.Issued, ct), "count", "Newly issued or amended", "/purchase-orders?status=Issued"));
        kpis.Add(new Kpi("unpaid", "Invoiced, not yet paid", await invoices.Where(i => i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.Rejected)
            .SumAsync(i => i.Total - i.PaidAmount, ct), "money", "Across submitted invoices", "/invoices"));
        kpis.Add(new Kpi("received", "Payments received", await Db.Payments.Where(p => p.Invoice!.SupplierId == supplierId && p.PaidOn >= start && p.PaidOn <= end)
            .SumAsync(p => p.Amount, ct), "money", "In the selected period", "/invoices?status=PartiallyPaid,Paid"));
        actions.AddRange(await invitations.OrderBy(r => r.Deadline).Take(MaxActions)
            .Select(r => new DashboardAction("quote", r.Reference + ": " + r.Title, "Submit a quotation", "/portal/invitations/" + r.Id, null, r.PublishedAt)).ToListAsync(ct));
        actions.AddRange(await orders.Where(o => o.Status == PurchaseOrderStatus.Issued).OrderBy(o => o.IssuedAt).Take(MaxActions)
            .Select(o => new DashboardAction("acknowledge", o.Reference + ": " + o.Title, "Acknowledge or decline", "/purchase-orders/" + o.Id, null, o.IssuedAt)).ToListAsync(ct));
        actions.AddRange(await invoices.Where(i => i.Status == InvoiceStatus.CorrectionRequired).OrderBy(i => i.UpdatedAt).Take(MaxActions)
            .Select(i => new DashboardAction("correct", i.SupplierInvoiceNo, "Correction requested: " + i.StatusReason, "/invoices/" + i.Id, i.Total, i.UpdatedAt)).ToListAsync(ct));
    }
}
