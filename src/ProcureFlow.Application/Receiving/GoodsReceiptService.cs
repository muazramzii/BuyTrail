using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;

namespace ProcureFlow.Application.Receiving;

public sealed record ReceiptListItem(
    Guid Id, string Reference, Guid PurchaseOrderId, string OrderReference, string Title, string SupplierName, string DepartmentName,
    GoodsReceiptStatus Status, DateOnly ReceivedDate, decimal Accepted, decimal Rejected, DateTimeOffset CreatedAt);

public sealed record ReceiptLineDto(
    int LineNo, string Description, string UnitCode, decimal Ordered, decimal PreviouslyAccepted, decimal Remaining,
    decimal AcceptedQuantity, decimal RejectedQuantity, string? RejectionReason);

public sealed record ReceiptDto(
    Guid Id, string Reference, Guid PurchaseOrderId, string OrderReference, string Title, string SupplierName, GoodsReceiptStatus Status,
    DateOnly ReceivedDate, string? DeliveryNoteNo, string? Notes, string CreatedBy, DateTimeOffset CreatedAt, string? PostedBy, DateTimeOffset? PostedAt,
    string? ReversedBy, DateTimeOffset? ReversedAt, string? ReversalReason, IReadOnlyList<ReceiptLineDto> Lines,
    bool CanEdit, bool CanPost, bool CanReverse, byte[] RowVersion);

public sealed record SaveReceiptLine(int LineNo, decimal AcceptedQuantity, decimal RejectedQuantity, string? RejectionReason);
public sealed record SaveReceiptRequest(
    Guid PurchaseOrderId, DateOnly ReceivedDate, string? DeliveryNoteNo, string? Notes, IReadOnlyList<SaveReceiptLine>? Lines, byte[]? RowVersion);

public sealed class GoodsReceiptService(UseCase uc, HistoryService history)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<ReceiptListItem>> ListAsync(ListQuery list, CancellationToken ct)
    {
        var query = Db.GoodsReceipts.AsNoTracking().VisibleTo(uc.User);
        if (list.Statuses<GoodsReceiptStatus>() is { Length: > 0 } statuses) query = query.Where(g => statuses.Contains(g.Status));
        if (list.DepartmentId is { } department) query = query.Where(g => g.PurchaseOrder!.DepartmentId == department);
        if (list.Term is { } term)
            query = query.Where(g => g.Reference.Contains(term) || g.PurchaseOrder!.Reference.Contains(term) || g.PurchaseOrder!.Supplier!.Name.Contains(term));
        return await query.SortBy(list.Sort, "-createdAt", new()
        {
            ["createdAt"] = g => g.CreatedAt,
            ["reference"] = g => g.Reference,
            ["receivedDate"] = g => g.ReceivedDate,
            ["status"] = g => g.Status
        }).Select(g => new ReceiptListItem(g.Id, g.Reference, g.PurchaseOrderId, g.PurchaseOrder!.Reference, g.PurchaseOrder.Title,
            g.PurchaseOrder.Supplier!.Name, g.PurchaseOrder.Department!.Name, g.Status, g.ReceivedDate,
            g.Lines.Sum(l => l.AcceptedQuantity), g.Lines.Sum(l => l.RejectedQuantity), g.CreatedAt)).ToPageAsync(list, ct);
    }

    public async Task<ReceiptDto> GetAsync(Guid id, CancellationToken ct)
    {
        var g = await Db.GoodsReceipts.AsNoTracking().VisibleTo(uc.User).Include(x => x.Lines)
            .Include(x => x.PurchaseOrder!).ThenInclude(o => o.Versions).ThenInclude(v => v.Lines).ThenInclude(l => l.Unit)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw Fail.NotFound("Goods receipt");
        var order = g.PurchaseOrder!;
        var names = await Db.NamesAsync([g.CreatedById, g.PostedById, g.ReversedById], ct);
        var accepted = await AcceptedBeforeAsync(g, ct);
        var manage = uc.User.Can(Permissions.ReceiptsManage) && g.Status == GoodsReceiptStatus.Draft;
        return new ReceiptDto(g.Id, g.Reference, order.Id, order.Reference, order.Title, order.Current.SupplierName, g.Status, g.ReceivedDate,
            g.DeliveryNoteNo, g.Notes, names.Of(g.CreatedById), g.CreatedAt, g.PostedById is null ? null : names.Of(g.PostedById), g.PostedAt,
            g.ReversedById is null ? null : names.Of(g.ReversedById), g.ReversedAt, g.ReversalReason,
            [.. order.Current.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var line = g.Lines.FirstOrDefault(x => x.LineNo == l.LineNo);
                var before = accepted.GetValueOrDefault(l.LineNo);
                return new ReceiptLineDto(l.LineNo, l.Description, l.Unit!.Code, l.Quantity, before, l.Quantity - before,
                    line?.AcceptedQuantity ?? 0, line?.RejectedQuantity ?? 0, line?.RejectionReason);
            })],
            manage, manage && order.IsWithSupplier, uc.User.Can(Permissions.ReceiptsReverse) && g.Status == GoodsReceiptStatus.Posted
                && order.Status != PurchaseOrderStatus.Closed, g.RowVersion);
    }

    public Task<ReceiptDto> CreateAsync(SaveReceiptRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var order = await LoadOrderLockedAsync(request.PurchaseOrderId, ct);
        var receipt = new GoodsReceipt(await Db.NextReferenceAsync("GRN", ct), order, request.ReceivedDate, request.DeliveryNoteNo, request.Notes,
            Lines(request), uc.User.UserId, uc.Now);
        Db.GoodsReceipts.Add(receipt);
        await uc.CommitStepAsync("receipt.created", receipt, receipt.Reference, ct);
        return await GetAsync(receipt.Id, ct);
    }, ct);

    public Task<ReceiptDto> UpdateAsync(Guid id, SaveReceiptRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var (receipt, order) = await LoadLockedAsync(id, request.RowVersion, ct);
        receipt.Update(order, request.ReceivedDate, request.DeliveryNoteNo, request.Notes, Lines(request), uc.Now);
        await uc.CommitStepAsync("receipt.updated", receipt, receipt.Reference, ct);
        return await GetAsync(id, ct);
    }, ct);

    public Task<ReceiptDto> PostAsync(Guid id, VersionedRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("receipt.post", new { id, request }, async () =>
        {
            var (receipt, order) = await LoadLockedAsync(id, request.RowVersion, ct);
            receipt.Post(order, await OrderProgress.LoadAsync(Db, order.Id, null, ct), uc.User.UserId, uc.Now);
            await uc.CommitStepAsync("receipt.posted", receipt, receipt.Reference, ct);
            await RefreshOrderAsync(order, ct);
            var requesterId = await Db.Requisitions.Where(r => r.Id == order.RequisitionId).Select(r => r.RequesterId).FirstAsync(ct);
            uc.Notify.Supplier(order.SupplierId, "Goods received", $"{receipt.Reference} was posted for {order.Reference}. You can invoice the accepted quantity.",
                PurchaseOrderService.Link(order.Id));
            uc.Notify.Users([requesterId, order.CreatedById], "Goods received", $"{receipt.Reference} was posted for {order.Reference}.", PurchaseOrderService.Link(order.Id));
            await Db.SaveChangesAsync(ct);
            return await GetAsync(id, ct);
        }, ct);

    public Task<ReceiptDto> ReverseAsync(Guid id, ReasonRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("receipt.reverse", new { id, request }, async () =>
        {
            var (receipt, order) = await LoadLockedAsync(id, request.RowVersion, ct);
            if (order.Status == PurchaseOrderStatus.Closed) throw Fail.Conflict("receipt.order_closed", "The order is closed, so its receipts are final.");
            receipt.Reverse(request.Reason ?? "", await OrderProgress.LoadAsync(Db, order.Id, null, ct), uc.User.UserId, uc.Now);
            await uc.CommitStepAsync("receipt.reversed", receipt, receipt.Reference, ct, request.Reason);
            await RefreshOrderAsync(order, ct);
            uc.Notify.Users([receipt.CreatedById, receipt.PostedById], "Receipt reversed", $"{receipt.Reference}: {request.Reason}", $"/receiving/{id}");
            uc.Notify.Supplier(order.SupplierId, "Goods receipt reversed", $"{receipt.Reference} for {order.Reference} was reversed.", PurchaseOrderService.Link(order.Id));
            await Db.SaveChangesAsync(ct);
            return await GetAsync(id, ct);
        }, ct);

    public async Task<IReadOnlyList<HistoryItem>> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (uc.User.SupplierId is not null || !await Db.GoodsReceipts.VisibleTo(uc.User).AnyAsync(g => g.Id == id, ct)) throw Fail.NotFound("Goods receipt");
        return await history.ForAsync(id, ct);
    }

    private async Task RefreshOrderAsync(PurchaseOrder order, CancellationToken ct)
    {
        order.RefreshReceiptStatus(await OrderProgress.LoadAsync(Db, order.Id, null, ct), uc.Now);
        await uc.CommitStepAsync("order.receipt_status_changed", order, order.Reference, ct);
    }

    /// <summary>Quantities accepted by other receipts: those posted earlier, or everything posted when this one is a draft.</summary>
    private async Task<Dictionary<int, decimal>> AcceptedBeforeAsync(GoodsReceipt g, CancellationToken ct)
    {
        var posted = Db.GoodsReceipts.Where(x => x.PurchaseOrderId == g.PurchaseOrderId && x.Id != g.Id && x.Status == GoodsReceiptStatus.Posted);
        if (g.PostedAt is { } postedAt) posted = posted.Where(x => x.PostedAt < postedAt);
        return await posted.SelectMany(x => x.Lines).GroupBy(l => l.LineNo).Select(x => new { x.Key, Sum = x.Sum(l => l.AcceptedQuantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
    }

    private async Task<(GoodsReceipt, PurchaseOrder)> LoadLockedAsync(Guid id, byte[]? rowVersion, CancellationToken ct)
    {
        var orderId = await Db.GoodsReceipts.VisibleTo(uc.User).Where(g => g.Id == id).Select(g => (Guid?)g.PurchaseOrderId).FirstOrDefaultAsync(ct)
            ?? throw Fail.NotFound("Goods receipt");
        var order = await LoadOrderLockedAsync(orderId, ct);
        var receipt = await Db.GoodsReceipts.Include(g => g.Lines).FirstAsync(g => g.Id == id, ct);
        UseCase.Expect(receipt, rowVersion);
        return (receipt, order);
    }

    private async Task<PurchaseOrder> LoadOrderLockedAsync(Guid orderId, CancellationToken ct)
    {
        await Db.LockAsync<PurchaseOrder>(orderId, ct);
        return await Db.PurchaseOrders.VisibleTo(uc.User).Include(o => o.Versions).ThenInclude(v => v.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw Fail.NotFound("Purchase order");
    }

    private static List<GoodsReceiptLineInput> Lines(SaveReceiptRequest r) =>
        [.. (r.Lines ?? []).Select(l => new GoodsReceiptLineInput(l.LineNo, l.AcceptedQuantity, l.RejectedQuantity, l.RejectionReason))];
}
