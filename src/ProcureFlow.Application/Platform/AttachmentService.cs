using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Platform;
using ProcureFlow.Domain.Receiving;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Platform;

public sealed record AttachmentDto(Guid Id, string FileName, string ContentType, long Size, string UploadedBy, DateTimeOffset UploadedAt);
public sealed record AttachmentList(IReadOnlyList<AttachmentDto> Items, bool CanEdit);
public sealed record AttachmentFile(Stream Content, string ContentType, string FileName);

/// <summary>Files follow the access rules of the document they belong to.</summary>
public sealed class AttachmentService(UseCase uc, IFileStore files)
{
    public const long MaxBytes = 10 * 1024 * 1024;
    private const int MaxPerDocument = 10;

    private static readonly Dictionary<string, (string ContentType, byte[] Signature)> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", "%PDF-"u8.ToArray()),
        [".png"] = ("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        [".jpg"] = ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".jpeg"] = ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", [0x50, 0x4B, 0x03, 0x04]),
        [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", [0x50, 0x4B, 0x03, 0x04])
    };

    private IAppDbContext Db => uc.Db;

    public async Task<AttachmentList> ListAsync(AttachmentOwner ownerType, Guid ownerId, CancellationToken ct)
    {
        var (canView, canEdit) = await AccessAsync(ownerType, ownerId, ct);
        if (!canView) throw Fail.NotFound("Document");
        var items = await Db.Attachments.AsNoTracking().Where(a => a.OwnerType == ownerType && a.OwnerId == ownerId).OrderBy(a => a.UploadedAt)
            .Select(a => new AttachmentDto(a.Id, a.FileName, a.ContentType, a.Size,
                Db.Users.Where(u => u.Id == a.UploadedById).Select(u => u.DisplayName).First(), a.UploadedAt)).ToListAsync(ct);
        return new AttachmentList(items, canEdit);
    }

    public async Task<AttachmentDto> UploadAsync(AttachmentOwner ownerType, Guid ownerId, string fileName, byte[] content, CancellationToken ct)
    {
        var (canView, canEdit) = await AccessAsync(ownerType, ownerId, ct);
        if (!canView) throw Fail.NotFound("Document");
        if (!canEdit) throw Fail.Forbidden("Files can only be added while this document is editable.");
        var name = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        name = string.Concat(name.Where(c => !char.IsControl(c)));
        if (name.Length is 0 or > 200) throw Fail.Validation("file", "The file name is missing or too long.");
        if (content.Length == 0) throw Fail.Validation("file", "The file is empty.");
        if (content.Length > MaxBytes) throw Fail.Validation("file", "Files can be up to 10 MB.");
        if (!Allowed.TryGetValue(Path.GetExtension(name), out var type) || !content.AsSpan().StartsWith(type.Signature))
            throw Fail.Validation("file", "Upload a PDF, PNG, JPG, DOCX or XLSX file.");
        if (await Db.Attachments.CountAsync(a => a.OwnerType == ownerType && a.OwnerId == ownerId, ct) >= MaxPerDocument)
            throw Fail.Rule("attachment.limit", $"A document can hold up to {MaxPerDocument} files.");

        var key = await files.SaveAsync(content, ct);
        var attachment = new Attachment(ownerType, ownerId, name, type.ContentType, content.Length, Convert.ToHexString(SHA256.HashData(content)), key, uc.User.UserId, uc.Now);
        Db.Attachments.Add(attachment);
        uc.Audit.Event("attachment.added", ownerType.ToString(), ownerId, name);
        await Db.SaveChangesAsync(ct);
        return new AttachmentDto(attachment.Id, name, type.ContentType, content.Length, uc.User.DisplayName, attachment.UploadedAt);
    }

    public async Task<AttachmentFile> DownloadAsync(Guid id, CancellationToken ct)
    {
        var attachment = await Db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw Fail.NotFound("File");
        if (!(await AccessAsync(attachment.OwnerType, attachment.OwnerId, ct)).CanView) throw Fail.NotFound("File");
        return new AttachmentFile(await files.OpenAsync(attachment.StorageKey, ct), attachment.ContentType, attachment.FileName);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var attachment = await Db.Attachments.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw Fail.NotFound("File");
        var (canView, canEdit) = await AccessAsync(attachment.OwnerType, attachment.OwnerId, ct);
        if (!canView) throw Fail.NotFound("File");
        if (!canEdit) throw Fail.Forbidden("Files can only be removed while this document is editable.");
        Db.Attachments.Remove(attachment);
        uc.Audit.Event("attachment.removed", attachment.OwnerType.ToString(), attachment.OwnerId, attachment.FileName);
        await Db.SaveChangesAsync(ct);
        await files.DeleteAsync(attachment.StorageKey, ct);
    }

    private async Task<(bool CanView, bool CanEdit)> AccessAsync(AttachmentOwner type, Guid id, CancellationToken ct)
    {
        var user = uc.User;
        switch (type)
        {
            case AttachmentOwner.Requisition when user.Can(Permissions.RequisitionsView):
                {
                    var r = await Db.Requisitions.VisibleTo(user).Where(x => x.Id == id).Select(x => new { x.RequesterId, x.Status }).FirstOrDefaultAsync(ct);
                    return (r is not null, r?.RequesterId == user.UserId && r.Status is (RequisitionStatus.Draft or RequisitionStatus.RevisionRequired));
                }
            case AttachmentOwner.Rfq:
                {
                    if (user.SupplierId is { } supplierId)
                        return (await Db.Rfqs.AnyAsync(r => r.Id == id && r.PublishedAt != null && r.Invitations.Any(i => i.SupplierId == supplierId), ct), false);
                    if (!user.Can(Permissions.RfqsView)) return (false, false);
                    var status = await Db.Rfqs.VisibleTo(user).Where(r => r.Id == id).Select(r => (RfqStatus?)r.Status).FirstOrDefaultAsync(ct);
                    return (status is not null, status == RfqStatus.Draft && user.Can(Permissions.RfqsManage));
                }
            case AttachmentOwner.Quotation:
                {
                    var q = await Db.Quotations.Where(x => x.Id == id).Select(x => new { x.SupplierId, x.RfqId, x.Rfq!.Status, x.Rfq.Deadline }).FirstOrDefaultAsync(ct);
                    if (q is null) return (false, false);
                    if (user.SupplierId is { } supplierId)
                        return (q.SupplierId == supplierId, q.SupplierId == supplierId && q.Status == RfqStatus.Open && q.Deadline >= uc.Now);
                    var visible = user.Can(Permissions.RfqsView) && q.Status is not (RfqStatus.Draft or RfqStatus.Open)
                        && await Db.Rfqs.VisibleTo(user).AnyAsync(r => r.Id == q.RfqId, ct);
                    return (visible, false);
                }
            case AttachmentOwner.GoodsReceipt when user.Can(Permissions.ReceiptsView) || user.SupplierId is not null:
                {
                    var status = await Db.GoodsReceipts.VisibleTo(user).Where(g => g.Id == id).Select(g => (GoodsReceiptStatus?)g.Status).FirstOrDefaultAsync(ct);
                    return (status is not null, status == GoodsReceiptStatus.Draft && user.Can(Permissions.ReceiptsManage));
                }
            case AttachmentOwner.Invoice when user.Can(Permissions.InvoicesView):
                {
                    var status = await Db.Invoices.VisibleTo(user).Where(i => i.Id == id).Select(i => (InvoiceStatus?)i.Status).FirstOrDefaultAsync(ct);
                    return (status is not null, status is (InvoiceStatus.Draft or InvoiceStatus.CorrectionRequired) && user.Can(Permissions.InvoicesSubmit));
                }
            default:
                return (false, false);
        }
    }
}
