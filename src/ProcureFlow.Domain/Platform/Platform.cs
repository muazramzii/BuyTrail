using ProcureFlow.Domain.Common;

namespace ProcureFlow.Domain.Platform;

public enum AttachmentOwner { Requisition, Rfq, Quotation, GoodsReceipt, Invoice }

public sealed class Attachment : Entity
{
    private Attachment() { }

    public Attachment(AttachmentOwner ownerType, Guid ownerId, string fileName, string contentType, long size, string sha256, string storageKey, Guid userId, DateTimeOffset now)
    {
        OwnerType = ownerType;
        OwnerId = ownerId;
        FileName = fileName;
        ContentType = contentType;
        Size = size;
        Sha256 = sha256;
        StorageKey = storageKey;
        UploadedById = userId;
        UploadedAt = now;
    }

    public AttachmentOwner OwnerType { get; private set; }
    public Guid OwnerId { get; private set; }
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long Size { get; private set; }
    public string Sha256 { get; private set; } = "";
    public string StorageKey { get; private set; } = "";
    public Guid UploadedById { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }
}

public sealed class Notification : Entity
{
    private Notification() { }

    public Notification(Guid outboxMessageId, Guid userId, string title, string message, string link, DateTimeOffset now)
    {
        OutboxMessageId = outboxMessageId;
        UserId = userId;
        Title = title;
        Message = message;
        Link = link;
        CreatedAt = now;
    }

    /// <summary>With UserId this is unique, so a retried delivery cannot notify twice.</summary>
    public Guid OutboxMessageId { get; private set; }
    public Guid UserId { get; private set; }
    public string Title { get; private set; } = "";
    public string Message { get; private set; } = "";
    public string Link { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}

public sealed class AuditEvent : Entity, IAppendOnly
{
    private AuditEvent() { }

    public AuditEvent(Guid? actorId, string actorName, string action, string entityType, Guid? entityId, string entityReference,
        string? reason, string? changesJson, string correlationId, DateTimeOffset now)
    {
        ActorId = actorId;
        ActorName = actorName;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        EntityReference = entityReference;
        Reason = reason;
        ChangesJson = changesJson;
        CorrelationId = correlationId;
        OccurredAt = now;
    }

    public long Sequence { get; private set; }
    public Guid? ActorId { get; private set; }
    public string ActorName { get; private set; } = "";
    public string Action { get; private set; } = "";
    public string EntityType { get; private set; } = "";
    public Guid? EntityId { get; private set; }
    public string EntityReference { get; private set; } = "";
    public string? Reason { get; private set; }
    public string? ChangesJson { get; private set; }
    public string CorrelationId { get; private set; } = "";
    public DateTimeOffset OccurredAt { get; private set; }
}

public sealed class OutboxMessage : Entity
{
    private OutboxMessage() { }

    public OutboxMessage(string type, string payloadJson, DateTimeOffset now)
    {
        Type = type;
        PayloadJson = payloadJson;
        OccurredAt = NextAttemptAt = now;
    }

    public long Sequence { get; private set; }
    public string Type { get; private set; } = "";
    public string PayloadJson { get; private set; } = "";
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }

    public void MarkProcessed(DateTimeOffset now) => (ProcessedAt, LastError) = (now, null);

    public void MarkFailed(string error, DateTimeOffset now)
    {
        Attempts++;
        LastError = error.Length > 1000 ? error[..1000] : error;
        NextAttemptAt = now.AddSeconds(Math.Min(3600, 5 * Math.Pow(2, Attempts)));
    }
}

public sealed class IdempotencyRecord : Entity
{
    private IdempotencyRecord() { }

    public IdempotencyRecord(Guid actorId, string operation, string key, string requestHash, DateTimeOffset now)
    {
        ActorId = actorId;
        Operation = operation;
        Key = key;
        RequestHash = requestHash;
        CreatedAt = now;
    }

    public Guid ActorId { get; private set; }
    public string Operation { get; private set; } = "";
    public string Key { get; private set; } = "";
    public string RequestHash { get; private set; } = "";
    public string ResponseJson { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }

    public void Complete(string responseJson) => ResponseJson = responseJson;
}

/// <summary>One login. Revoking it invalidates every access and refresh token issued under it.</summary>
public sealed class UserSession : Entity
{
    private readonly List<RefreshToken> _tokens = [];

    private UserSession() { }

    public UserSession(Guid userId, string userAgent, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        UserId = userId;
        UserAgent = userAgent.Length > 300 ? userAgent[..300] : userAgent;
        CreatedAt = now;
        ExpiresAt = expiresAt;
    }

    public Guid UserId { get; private set; }
    public string UserAgent { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevokedReason { get; private set; }
    public IReadOnlyCollection<RefreshToken> Tokens => _tokens;

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
    public void AddToken(RefreshToken token) => _tokens.Add(token);

    public void Revoke(string reason, DateTimeOffset now)
    {
        if (RevokedAt is not null) return;
        RevokedAt = now;
        RevokedReason = reason;
    }
}

public sealed class RefreshToken : Entity
{
    private RefreshToken() { }

    public RefreshToken(Guid sessionId, string tokenHash, DateTimeOffset now)
    {
        SessionId = sessionId;
        TokenHash = tokenHash;
        CreatedAt = now;
    }

    public Guid SessionId { get; private set; }
    public UserSession? Session { get; private set; }
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }

    public void MarkUsed(DateTimeOffset now) => UsedAt = now;
}
