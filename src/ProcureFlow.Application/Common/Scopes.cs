using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Security;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Common;

/// <summary>Limits every query to the rows the caller may see. Lists, details, exports and downloads all go through here.</summary>
public static class Scopes
{
    private static bool SeesAll(ICurrentUser user, params string[] roles) => roles.Any(user.Is);

    public static IQueryable<Requisition> VisibleTo(this IQueryable<Requisition> query, ICurrentUser user)
    {
        var me = user.UserId;
        var managed = user.ManagedDepartmentIds;
        var all = SeesAll(user, Roles.FinanceOfficer, Roles.FinanceManager, Roles.ProcurementOfficer, Roles.Auditor);
        return query.Where(r => r.RequesterId == me
            || (r.SubmittedAt != null && (all || managed.Contains(r.DepartmentId))));
    }

    public static IQueryable<BudgetAllocation> VisibleTo(this IQueryable<BudgetAllocation> query, ICurrentUser user)
    {
        if (SeesAll(user, Roles.FinanceOfficer, Roles.FinanceManager, Roles.Auditor, Roles.Admin)) return query;
        var managed = user.ManagedDepartmentIds;
        return query.Where(b => managed.Contains(b.DepartmentId));
    }

    /// <summary>Internal view of RFQs. Suppliers use the portal queries instead.</summary>
    public static IQueryable<Rfq> VisibleTo(this IQueryable<Rfq> query, ICurrentUser user)
    {
        if (SeesAll(user, Roles.ProcurementOfficer, Roles.FinanceOfficer, Roles.FinanceManager, Roles.Auditor)) return query;
        var managed = user.ManagedDepartmentIds;
        return query.Where(r => r.Status != RfqStatus.Draft && managed.Contains(r.DepartmentId));
    }

    public static IQueryable<PurchaseOrder> VisibleTo(this IQueryable<PurchaseOrder> query, ICurrentUser user)
    {
        if (SeesAll(user, Roles.ProcurementOfficer, Roles.FinanceOfficer, Roles.FinanceManager, Roles.Auditor)) return query;
        if (user.SupplierId is { } supplierId)
            return query.Where(o => o.SupplierId == supplierId && o.IssuedAt != null);
        var managed = user.ManagedDepartmentIds;
        var receiving = user.ReceivingDepartmentIds;
        return query.Where(o => managed.Contains(o.DepartmentId) || (o.IssuedAt != null && receiving.Contains(o.DepartmentId)));
    }

    /// <summary>Suppliers see posted receipts for their own orders, since those decide what they may bill.</summary>
    public static IQueryable<GoodsReceipt> VisibleTo(this IQueryable<GoodsReceipt> query, ICurrentUser user)
    {
        if (SeesAll(user, Roles.ProcurementOfficer, Roles.FinanceOfficer, Roles.FinanceManager, Roles.Auditor)) return query;
        if (user.SupplierId is { } supplierId)
            return query.Where(g => g.PurchaseOrder!.SupplierId == supplierId && g.Status != GoodsReceiptStatus.Draft);
        var managed = user.ManagedDepartmentIds;
        var receiving = user.ReceivingDepartmentIds;
        return query.Where(g => managed.Contains(g.PurchaseOrder!.DepartmentId) || receiving.Contains(g.PurchaseOrder!.DepartmentId));
    }

    public static IQueryable<Invoice> VisibleTo(this IQueryable<Invoice> query, ICurrentUser user)
    {
        if (SeesAll(user, Roles.FinanceOfficer, Roles.FinanceManager, Roles.ProcurementOfficer, Roles.Auditor))
            return query.Where(i => i.Status != InvoiceStatus.Draft);
        if (user.SupplierId is { } supplierId) return query.Where(i => i.SupplierId == supplierId);
        return query.Where(_ => false);
    }
}
