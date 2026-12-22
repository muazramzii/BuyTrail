using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Reporting;

public sealed record ReportFilter(DateOnly? From, DateOnly? To, Guid? DepartmentId);
public sealed record SpendingRow(string Department, string Category, string Supplier, int Payments, decimal Amount);
public sealed record SupplierPerformanceRow(
    string Supplier, int Invitations, int Quotations, decimal ResponseRate, int Awards, int Orders, decimal OrderValue,
    int Deliveries, decimal? OnTimeRate, decimal? RejectionRate, int Invoices, int InvoiceExceptions);
public sealed record CycleTimeRow(
    Guid RequisitionId, string Reference, string Title, string Department, DateTimeOffset SubmittedAt, decimal? ApprovalDays,
    decimal? SourcingDays, decimal? DeliveryDays, decimal? TotalDays);
public sealed record CommitmentRow(
    Guid OrderId, string Reference, string Title, string Supplier, string Department, string Status, decimal Total, decimal Paid,
    decimal Outstanding, DateOnly ExpectedDeliveryDate, int DaysOverdue);

public sealed class ReportService(UseCase uc)
{
    private IAppDbContext Db => uc.Db;

    private (DateOnly From, DateOnly To) Period(ReportFilter f)
    {
        var to = f.To ?? uc.Today;
        var from = f.From ?? new DateOnly(to.Year, 1, 1);
        if (from > to) throw Fail.Validation("from", "The start date must be before the end date.");
        return (from, to);
    }

    private IQueryable<PurchaseOrder> Orders(ReportFilter f)
    {
        var orders = Db.PurchaseOrders.AsNoTracking().VisibleTo(uc.User);
        return f.DepartmentId is { } department ? orders.Where(o => o.DepartmentId == department) : orders;
    }

    public async Task<IReadOnlyList<SpendingRow>> SpendingAsync(ReportFilter f, CancellationToken ct)
    {
        var (from, to) = Period(f);
        var orders = Orders(f);
        var rows = await Db.Payments.AsNoTracking().Where(p => p.PaidOn >= from && p.PaidOn <= to && orders.Any(o => o.Id == p.Invoice!.PurchaseOrderId))
            .GroupBy(p => new
            {
                Department = p.Invoice!.PurchaseOrder!.Department!.Name,
                Category = p.Invoice.PurchaseOrder.BudgetAllocation!.Category!.Name,
                Supplier = p.Invoice.Supplier!.Name
            })
            .Select(g => new { g.Key.Department, g.Key.Category, g.Key.Supplier, Count = g.Count(), Amount = g.Sum(p => p.Amount) })
            .OrderByDescending(r => r.Amount).ToListAsync(ct);
        return [.. rows.Select(r => new SpendingRow(r.Department, r.Category, r.Supplier, r.Count, r.Amount))];
    }

    public async Task<IReadOnlyList<SupplierPerformanceRow>> SupplierPerformanceAsync(ReportFilter f, CancellationToken ct)
    {
        var (from, to) = Period(f);
        var (start, end) = (from.StartOfDayUtc(), to.AddDays(1).StartOfDayUtc());
        var rfqs = Db.Rfqs.AsNoTracking().VisibleTo(uc.User).Where(r => r.PublishedAt >= start && r.PublishedAt < end && (f.DepartmentId == null || r.DepartmentId == f.DepartmentId));
        var invitations = await rfqs.SelectMany(r => r.Invitations).GroupBy(i => i.SupplierId)
            .Select(g => new { g.Key, Count = g.Count(), Quoted = g.Count(i => i.Status == InvitationStatus.Quoted) }).ToDictionaryAsync(g => g.Key, ct);
        var awards = await Db.Awards.AsNoTracking().Where(a => a.Status == AwardStatus.Approved && rfqs.Any(r => r.Id == a.RfqId))
            .GroupBy(a => a.SupplierId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var issued = Orders(f).Where(o => o.IssuedAt >= start && o.IssuedAt < end && o.Status != PurchaseOrderStatus.Cancelled);
        var orders = await issued.Select(o => new
        {
            o.Id,
            o.SupplierId,
            o.Status,
            Version = o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo).Select(v => new { v.Total, v.ExpectedDeliveryDate }).First()
        }).ToListAsync(ct);
        var receipts = await Db.GoodsReceipts.AsNoTracking().Where(g => g.Status == GoodsReceiptStatus.Posted && issued.Any(o => o.Id == g.PurchaseOrderId))
            .Select(g => new { g.PurchaseOrderId, g.ReceivedDate, Accepted = g.Lines.Sum(l => l.AcceptedQuantity), Rejected = g.Lines.Sum(l => l.RejectedQuantity) }).ToListAsync(ct);
        var invoices = await Db.Invoices.AsNoTracking().Where(i => i.Status != InvoiceStatus.Draft && issued.Any(o => o.Id == i.PurchaseOrderId))
            .Select(i => new { i.SupplierId, HadException = i.MatchResults.Any(m => !m.Passed) }).ToListAsync(ct);
        var ids = invitations.Keys.Concat(orders.Select(o => o.SupplierId)).Distinct().ToList();
        var names = await Db.Suppliers.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        return [.. ids.Select(id =>
        {
            var invited = invitations.GetValueOrDefault(id);
            var own = orders.Where(o => o.SupplierId == id).ToList();
            var deliveries = own.SelectMany(o => receipts.Where(r => r.PurchaseOrderId == o.Id).Select(r => new { r.Accepted, r.Rejected, OnTime = r.ReceivedDate <= o.Version.ExpectedDeliveryDate })).ToList();
            var handled = deliveries.Sum(d => d.Accepted + d.Rejected);
            var billed = invoices.Where(i => i.SupplierId == id).ToList();
            return new SupplierPerformanceRow(names[id], invited?.Count ?? 0, invited?.Quoted ?? 0, Percent(invited?.Quoted ?? 0, invited?.Count ?? 0) ?? 0,
                awards.GetValueOrDefault(id), own.Count, own.Sum(o => o.Version.Total), deliveries.Count, Percent(deliveries.Count(d => d.OnTime), deliveries.Count),
                Percent(deliveries.Sum(d => d.Rejected), handled), billed.Count, billed.Count(b => b.HadException));
        }).OrderByDescending(r => r.OrderValue).ThenBy(r => r.Supplier)];
    }

    public async Task<IReadOnlyList<CycleTimeRow>> CycleTimeAsync(ReportFilter f, CancellationToken ct)
    {
        var (from, to) = Period(f);
        var (start, end) = (from.StartOfDayUtc(), to.AddDays(1).StartOfDayUtc());
        var requests = await Db.Requisitions.AsNoTracking().VisibleTo(uc.User)
            .Where(r => r.SubmittedAt >= start && r.SubmittedAt < end && (f.DepartmentId == null || r.DepartmentId == f.DepartmentId))
            .Select(r => new
            {
                r.Id,
                r.Reference,
                r.Title,
                Department = r.Department!.Name,
                SubmittedAt = r.Snapshots.Min(s => s.SubmittedAt),
                r.ApprovedAt,
                Order = Db.PurchaseOrders.Where(o => o.RequisitionId == r.Id && o.Status != PurchaseOrderStatus.Cancelled).Select(o => new
                {
                    // The first issue date, so a later amendment does not stretch the sourcing time.
                    IssuedAt = o.Versions.Where(v => v.IssuedAt != null).Min(v => v.IssuedAt),
                    Complete = o.Status == PurchaseOrderStatus.Received || (o.Status == PurchaseOrderStatus.Closed && !o.IsShortClosed),
                    LastReceipt = Db.GoodsReceipts.Where(g => g.PurchaseOrderId == o.Id && g.Status == GoodsReceiptStatus.Posted).Max(g => g.PostedAt)
                }).FirstOrDefault()
            }).OrderByDescending(r => r.SubmittedAt).Take(500).ToListAsync(ct);
        return [.. requests.Select(r =>
        {
            var delivered = r.Order is { Complete: true } ? r.Order.LastReceipt : null;
            return new CycleTimeRow(r.Id, r.Reference, r.Title, r.Department, r.SubmittedAt, Days(r.SubmittedAt, r.ApprovedAt), Days(r.ApprovedAt, r.Order?.IssuedAt),
                Days(r.Order?.IssuedAt, delivered), Days(r.SubmittedAt, delivered));
        })];
    }

    public async Task<IReadOnlyList<CommitmentRow>> CommitmentsAsync(ReportFilter f, CancellationToken ct)
    {
        var today = uc.Today;
        var rows = await Orders(f).Where(o => o.OutstandingCommitment > 0).Select(o => new
        {
            o.Id,
            o.Reference,
            o.Title,
            Supplier = o.Supplier!.Name,
            Department = o.Department!.Name,
            o.Status,
            o.PaidAmount,
            o.OutstandingCommitment,
            Version = o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo).Select(v => new { v.Total, v.ExpectedDeliveryDate }).First()
        }).OrderByDescending(o => o.OutstandingCommitment).ToListAsync(ct);
        return [.. rows.Select(o => new CommitmentRow(o.Id, o.Reference, o.Title, o.Supplier, o.Department, o.Status.ToString(), o.Version.Total, o.PaidAmount,
            o.OutstandingCommitment, o.Version.ExpectedDeliveryDate,
            o.Status == PurchaseOrderStatus.Received ? 0 : Math.Max(0, today.DayNumber - o.Version.ExpectedDeliveryDate.DayNumber)))];
    }

    private static decimal? Percent(decimal part, decimal whole) => whole == 0 ? null : Math.Round(part / whole * 100, 1, MidpointRounding.AwayFromZero);

    private static decimal? Days(DateTimeOffset? from, DateTimeOffset? to) =>
        from is null || to is null ? null : Math.Round((decimal)(to.Value - from.Value).TotalDays, 1, MidpointRounding.AwayFromZero);
}
