using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Sourcing;

public sealed record PortalInvitationItem(
    Guid RfqId, string Reference, string Title, RfqStatus RfqStatus, InvitationStatus InvitationStatus, DateTimeOffset? Deadline,
    decimal? QuotedTotal, string Outcome);

public sealed record PortalQuoteVersion(
    int VersionNo, decimal Subtotal, decimal TaxTotal, decimal ShippingAmount, decimal Total, int DeliveryDays, int WarrantyMonths,
    int PaymentTermDays, DateOnly ValidUntil, string? Terms, DateTimeOffset SubmittedAt, IReadOnlyList<QuoteLineDto> Lines);

public sealed record PortalInvitation(
    Guid RfqId, string Reference, string Title, string Terms, RfqStatus RfqStatus, InvitationStatus InvitationStatus, DateTimeOffset? Deadline,
    string Outcome, IReadOnlyList<RfqLineDto> Lines, Guid? QuotationId, string? QuotationReference, IReadOnlyList<PortalQuoteVersion> Versions, bool CanQuote);

public sealed record SubmitQuoteLine(Guid RfqLineId, decimal UnitPrice, decimal TaxRate);

public sealed record SubmitQuoteRequest(
    decimal ShippingAmount, int DeliveryDays, int WarrantyMonths, int PaymentTermDays, DateOnly ValidUntil, string? Terms,
    IReadOnlyList<SubmitQuoteLine>? Lines);

/// <summary>What a supplier may see of an RFQ: the request itself and only its own quotation.</summary>
public sealed class PortalService(UseCase uc)
{
    private IAppDbContext Db => uc.Db;
    private Guid SupplierId => uc.User.SupplierId ?? throw Fail.Forbidden("This account is not linked to a supplier.");

    public async Task<PagedResult<PortalInvitationItem>> ListAsync(ListQuery list, CancellationToken ct)
    {
        var supplierId = SupplierId;
        var query = Invited(supplierId);
        if (list.Statuses<RfqStatus>() is { Length: > 0 } statuses) query = query.Where(r => statuses.Contains(r.Status));
        if (list.Term is { } term) query = query.Where(r => r.Reference.Contains(term) || r.Title.Contains(term));
        var page = await query.OrderByDescending(r => r.PublishedAt).Select(r => new
        {
            r.Id,
            r.Reference,
            r.Title,
            r.Status,
            r.Deadline,
            Invitation = r.Invitations.Where(i => i.SupplierId == supplierId).Select(i => i.Status).First(),
            Total = Db.Quotations.Where(q => q.RfqId == r.Id && q.SupplierId == supplierId)
                .SelectMany(q => q.Versions.Where(v => v.VersionNo == q.CurrentVersionNo)).Select(v => (decimal?)v.Total).FirstOrDefault(),
            Winner = Db.Awards.Where(a => a.RfqId == r.Id && a.Status == AwardStatus.Approved).Select(a => (Guid?)a.SupplierId).FirstOrDefault()
        }).ToPageAsync(list, ct);
        return new PagedResult<PortalInvitationItem>(
            [.. page.Items.Select(r => new PortalInvitationItem(r.Id, r.Reference, r.Title, r.Status, r.Invitation, r.Deadline, r.Total,
                Outcome(r.Status, r.Winner, supplierId)))], page.Page, page.PageSize, page.Total);
    }

    public async Task<PortalInvitation> GetAsync(Guid rfqId, CancellationToken ct)
    {
        var supplierId = SupplierId;
        var rfq = await Invited(supplierId).Include(r => r.Lines).ThenInclude(l => l.Unit).Include(r => r.Invitations.Where(i => i.SupplierId == supplierId))
            .FirstOrDefaultAsync(r => r.Id == rfqId, ct) ?? throw Fail.NotFound("Invitation");
        var quotation = await Db.Quotations.AsNoTracking().Include(q => q.Versions).ThenInclude(v => v.Lines)
            .FirstOrDefaultAsync(q => q.RfqId == rfqId && q.SupplierId == supplierId, ct);
        var winner = await Db.Awards.Where(a => a.RfqId == rfqId && a.Status == AwardStatus.Approved).Select(a => (Guid?)a.SupplierId).FirstOrDefaultAsync(ct);
        return new PortalInvitation(rfq.Id, rfq.Reference, rfq.Title, rfq.Terms, rfq.Status, rfq.InvitationFor(supplierId).Status, rfq.Deadline,
            Outcome(rfq.Status, winner, supplierId), RfqService.LineDtos(rfq), quotation?.Id, quotation?.Reference,
            [.. (quotation?.Versions ?? []).OrderByDescending(v => v.VersionNo).Select(v => new PortalQuoteVersion(v.VersionNo, v.Subtotal, v.TaxTotal,
                v.ShippingAmount, v.Total, v.DeliveryDays, v.WarrantyMonths, v.PaymentTermDays, v.ValidUntil, v.Terms, v.SubmittedAt,
                [.. v.Lines.OrderBy(l => l.LineNo).Select(l => new QuoteLineDto(l.RfqLineId, l.LineNo, l.Quantity, l.UnitPrice, l.TaxRate, l.NetAmount, l.TaxAmount))]))],
            rfq.Status == RfqStatus.Open && rfq.Deadline >= uc.Now);
    }

    public Task<PortalInvitation> SubmitQuoteAsync(Guid rfqId, SubmitQuoteRequest request, CancellationToken ct) =>
        uc.RunIdempotentAsync("quotation.submit", new { rfqId, request }, async () =>
        {
            var supplierId = SupplierId;
            var rfq = await LoadLockedAsync(rfqId, supplierId, ct);
            var quotation = await Db.Quotations.FirstOrDefaultAsync(q => q.RfqId == rfqId && q.SupplierId == supplierId, ct);
            if (quotation is null)
            {
                quotation = new Quotation(await Db.NextReferenceAsync("QUO", ct), rfqId, supplierId, uc.Now);
                Db.Quotations.Add(quotation);
            }
            quotation.Submit(rfq, new QuotationOffer(request.ShippingAmount, request.DeliveryDays, request.WarrantyMonths, request.PaymentTermDays,
                request.ValidUntil, request.Terms, [.. (request.Lines ?? []).Select(l => new QuotationLineInput(l.RfqLineId, l.UnitPrice, l.TaxRate))]),
                uc.User.UserId, uc.Now);
            rfq.InvitationFor(supplierId).MarkQuoted(uc.Now);
            uc.Notify.Users([rfq.CreatedById], "Quotation received", $"A supplier responded to {rfq.Reference}. Prices stay sealed until it closes.", RfqService.Link(rfqId));
            await uc.CommitStepAsync(quotation.CurrentVersionNo == 1 ? "quotation.submitted" : "quotation.revised", quotation, quotation.Reference, ct);
            return await GetAsync(rfqId, ct);
        }, ct);

    public Task<PortalInvitation> DeclineAsync(Guid rfqId, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var supplierId = SupplierId;
        var rfq = await LoadLockedAsync(rfqId, supplierId, ct);
        rfq.RequireAcceptingQuotes(uc.Now);
        rfq.InvitationFor(supplierId).Decline(uc.Now);
        uc.Audit.Event("rfq.invitation_declined", nameof(Rfq), rfqId, rfq.Reference);
        uc.Notify.Users([rfq.CreatedById], "Invitation declined", $"{uc.User.DisplayName} declined to quote for {rfq.Reference}.", RfqService.Link(rfqId));
        await Db.SaveChangesAsync(ct);
        return await GetAsync(rfqId, ct);
    }, ct);

    private IQueryable<Rfq> Invited(Guid supplierId) => Db.Rfqs.AsNoTracking()
        .Where(r => r.PublishedAt != null && r.Invitations.Any(i => i.SupplierId == supplierId));

    private async Task<Rfq> LoadLockedAsync(Guid rfqId, Guid supplierId, CancellationToken ct)
    {
        if (!await Invited(supplierId).AnyAsync(r => r.Id == rfqId, ct)) throw Fail.NotFound("Invitation");
        await Db.LockAsync<Rfq>(rfqId, ct);
        return await Db.Rfqs.Include(r => r.Lines).Include(r => r.Invitations).FirstAsync(r => r.Id == rfqId, ct);
    }

    private static string Outcome(RfqStatus status, Guid? winner, Guid supplierId) => status switch
    {
        RfqStatus.Awarded when winner == supplierId => "Won",
        RfqStatus.Awarded => "NotSelected",
        RfqStatus.Cancelled => "Cancelled",
        RfqStatus.Open => "Open",
        _ => "UnderReview"
    };
}
