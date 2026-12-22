using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;

namespace ProcureFlow.Application.Purchasing;

/// <summary>Totals already billed against an order by invoices that passed matching.</summary>
public sealed record BilledTotals(decimal Total, decimal Shipping);

/// <summary>
/// Derives received and billed quantities from posted documents. Read it while holding the order
/// lock when the result decides whether something may be posted.
/// </summary>
public static class OrderProgress
{
    public static async Task<List<LineProgress>> LoadAsync(IAppDbContext db, Guid orderId, Guid? excludeInvoiceId, CancellationToken ct)
    {
        var receipts = await db.GoodsReceipts.AsNoTracking()
            .Where(g => g.PurchaseOrderId == orderId && g.Status == GoodsReceiptStatus.Posted)
            .SelectMany(g => g.Lines).GroupBy(l => l.LineNo)
            .Select(g => new { LineNo = g.Key, Accepted = g.Sum(l => l.AcceptedQuantity), Rejected = g.Sum(l => l.RejectedQuantity) })
            .ToDictionaryAsync(x => x.LineNo, ct);
        var holding = Invoice.HoldingStatuses;
        var invoiced = await db.Invoices.AsNoTracking()
            .Where(i => i.PurchaseOrderId == orderId && i.Id != excludeInvoiceId && holding.Contains(i.Status))
            .SelectMany(i => i.Lines).GroupBy(l => l.LineNo)
            .Select(g => new { LineNo = g.Key, Quantity = g.Sum(l => l.Quantity) })
            .ToDictionaryAsync(x => x.LineNo, x => x.Quantity, ct);
        var lines = await db.PurchaseOrders.Where(o => o.Id == orderId)
            .SelectMany(o => o.Versions.Where(v => v.VersionNo == o.CurrentVersionNo)).SelectMany(v => v.Lines).Select(l => l.LineNo).ToListAsync(ct);
        return [.. lines.Order().Select(n => new LineProgress(n, receipts.GetValueOrDefault(n)?.Accepted ?? 0,
            receipts.GetValueOrDefault(n)?.Rejected ?? 0, invoiced.GetValueOrDefault(n)))];
    }

    public static async Task<BilledTotals> BilledAsync(IAppDbContext db, Guid orderId, Guid? excludeInvoiceId, CancellationToken ct)
    {
        var holding = Invoice.HoldingStatuses;
        return await db.Invoices.AsNoTracking()
            .Where(i => i.PurchaseOrderId == orderId && i.Id != excludeInvoiceId && holding.Contains(i.Status))
            .GroupBy(_ => 1).Select(g => new BilledTotals(g.Sum(i => i.Total), g.Sum(i => i.ShippingAmount)))
            .SingleOrDefaultAsync(ct) ?? new BilledTotals(0, 0);
    }
}
