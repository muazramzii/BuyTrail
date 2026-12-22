using System.Text.Json;
using ProcureFlow.Domain.Platform;

namespace ProcureFlow.Application.Common;

public sealed record NotificationMessage(
    string Title, string Message, string Link, Guid[] UserIds, string[] Roles, Guid? SupplierId, Guid? ActorId);

/// <summary>Queues notifications in the outbox, so they are sent only if the business change commits.</summary>
public sealed class Notifier(IAppDbContext db, ICurrentUser user, TimeProvider clock)
{
    public const string MessageType = "notification";

    public void Users(IEnumerable<Guid?> userIds, string title, string message, string link)
    {
        var ids = userIds.OfType<Guid>().Distinct().ToArray();
        if (ids.Length > 0) Queue(new NotificationMessage(title, message, link, ids, [], null, Actor));
    }

    public void Role(string role, string title, string message, string link) =>
        Queue(new NotificationMessage(title, message, link, [], [role], null, Actor));

    public void Supplier(Guid supplierId, string title, string message, string link) =>
        Queue(new NotificationMessage(title, message, link, [], [], supplierId, Actor));

    private Guid? Actor => user.IsSystem ? null : user.UserId;

    private void Queue(NotificationMessage message) =>
        db.OutboxMessages.Add(new OutboxMessage(MessageType, JsonSerializer.Serialize(message), clock.GetUtcNow()));
}
