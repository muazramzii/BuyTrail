using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Platform;

namespace ProcureFlow.Application.Platform;

public sealed record NotificationDto(Guid Id, string Title, string Message, string Link, DateTimeOffset CreatedAt, bool IsRead);
public sealed record NotificationPage(IReadOnlyList<NotificationDto> Items, int Page, int PageSize, int Total, int Unread);

public sealed class NotificationService(IAppDbContext db, ICurrentUser user, TimeProvider clock)
{
    public async Task<NotificationPage> ListAsync(ListQuery list, CancellationToken ct)
    {
        var mine = db.Notifications.AsNoTracking().Where(n => n.UserId == user.UserId);
        var page = await (list.Status == "Unread" ? mine.Where(n => n.ReadAt == null) : mine).OrderByDescending(n => n.CreatedAt)
            .Select(n => new NotificationDto(n.Id, n.Title, n.Message, n.Link, n.CreatedAt, n.ReadAt != null)).ToPageAsync(list, ct);
        return new NotificationPage(page.Items, page.Page, page.PageSize, page.Total, await mine.CountAsync(n => n.ReadAt == null, ct));
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct)
    {
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.UserId == user.UserId, ct) ?? throw Fail.NotFound("Notification");
        notification.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    public Task MarkAllReadAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return db.Notifications.Where(n => n.UserId == user.UserId && n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
    }
}

/// <summary>Delivers queued notifications. Safe to run repeatedly: a unique index stops duplicates.</summary>
public sealed class OutboxDispatcher(IAppDbContext db, INotificationPusher pusher, TimeProvider clock)
{
    private const int BatchSize = 50;

    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.OutboxMessages.Where(m => m.ProcessedAt == null && m.NextAttemptAt <= now).OrderBy(m => m.Sequence)
            .Take(BatchSize).Select(m => m.Id).ToListAsync(ct);
        var delivered = 0;
        foreach (var id in ids)
        {
            db.ChangeTracker.Clear();
            var message = await db.OutboxMessages.FirstAsync(m => m.Id == id, ct);
            if (message.ProcessedAt is not null) continue;
            try
            {
                var created = await CreateAsync(message, ct);
                message.MarkProcessed(now);
                await db.SaveChangesAsync(ct);
                delivered++;
                // The row is the source of truth. A missed push still shows on the next page load.
                foreach (var n in created) await PushQuietlyAsync(n, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                var failed = await db.OutboxMessages.FirstAsync(m => m.Id == id, ct);
                if (failed.ProcessedAt is not null) continue;
                failed.MarkFailed(ex.Message, now);
                await db.SaveChangesAsync(ct);
            }
        }
        return delivered;
    }

    private async Task<List<Notification>> CreateAsync(OutboxMessage outbox, CancellationToken ct)
    {
        if (outbox.Type != Notifier.MessageType) throw new InvalidOperationException($"Unknown outbox message type {outbox.Type}.");
        var message = JsonSerializer.Deserialize<NotificationMessage>(outbox.PayloadJson)!;
        var recipients = await db.Users.Where(u => u.IsActive && u.Id != message.ActorId && (message.UserIds.Contains(u.Id)
                || db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && message.Roles.Contains(r.Name!)))
                || (message.SupplierId != null && db.SupplierUsers.Any(s => s.UserId == u.Id && s.SupplierId == message.SupplierId))))
            .Select(u => u.Id).ToListAsync(ct);
        var already = await db.Notifications.Where(n => n.OutboxMessageId == outbox.Id).Select(n => n.UserId).ToListAsync(ct);
        var created = recipients.Except(already)
            .Select(id => new Notification(outbox.Id, id, message.Title, message.Message, message.Link, outbox.OccurredAt)).ToList();
        db.Notifications.AddRange(created);
        return created;
    }

    private async Task PushQuietlyAsync(Notification n, CancellationToken ct)
    {
        try
        {
            await pusher.PushAsync(n.UserId, new NotificationPayload(n.Id, n.Title, n.Message, n.Link, n.CreatedAt), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nobody listening, or the hub is restarting.
        }
    }
}
