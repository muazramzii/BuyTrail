using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Platform;

namespace ProcureFlow.Application.Common;

/// <summary>Writes audit events in the caller's transaction, with before and after values taken from the change tracker.</summary>
public sealed class AuditTrail(IAppDbContext db, ICurrentUser user, TimeProvider clock)
{
    private static readonly string[] Sensitive = ["password", "token", "hash", "secret", "stamp"];
    private static readonly string[] Noise = ["RowVersion", "UpdatedAt", "Id", "NormalizedEmail", "NormalizedUserName"];
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public void Record(string action, object entity, string reference, string? reason = null)
    {
        var entry = db.Entry(entity);
        entry.DetectChanges();
        var added = entry.State == EntityState.Added;
        var changes = entry.Properties
            .Where(p => !Noise.Contains(p.Metadata.Name) && (added ? p.CurrentValue is not null : p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)))
            .ToDictionary(p => p.Metadata.Name, p => IsSensitive(p.Metadata.Name)
                ? new Change("[redacted]", "[redacted]")
                : new Change(added ? null : p.OriginalValue, p.CurrentValue));
        var id = entity switch
        {
            Entity e => e.Id,
            Identity.AppUser u => u.Id,
            _ => (Guid?)null
        };
        Write(action, entity.GetType().Name.Replace("AppUser", "User"), id, reference, reason,
            changes.Count == 0 ? null : JsonSerializer.Serialize(changes, Json));
    }

    public void Event(string action, string entityType, Guid? entityId, string reference, string? reason = null,
        Guid? actorId = null, string? actorName = null) =>
        db.AuditEvents.Add(new AuditEvent(actorId ?? (user.IsSystem ? null : user.UserId), actorName ?? user.DisplayName,
            action, entityType, entityId, reference, reason, null, user.CorrelationId, clock.GetUtcNow()));

    private void Write(string action, string entityType, Guid? entityId, string reference, string? reason, string? changes) =>
        db.AuditEvents.Add(new AuditEvent(user.IsSystem ? null : user.UserId, user.DisplayName, action, entityType, entityId,
            reference, reason, changes, user.CorrelationId, clock.GetUtcNow()));

    private static bool IsSensitive(string name) => Sensitive.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private sealed record Change(object? Before, object? After);
}
