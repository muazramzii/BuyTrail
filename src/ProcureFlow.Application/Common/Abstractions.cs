using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.AspNetCore.Identity;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Platform;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Application.Common;

public interface IAppDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<IdentityRole<Guid>> Roles { get; }
    DbSet<IdentityUserRole<Guid>> UserRoles { get; }
    DbSet<UserSession> UserSessions { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Department> Departments { get; }
    DbSet<CostCentre> CostCentres { get; }
    DbSet<Category> Categories { get; }
    DbSet<Unit> Units { get; }
    DbSet<FiscalYear> FiscalYears { get; }
    DbSet<Supplier> Suppliers { get; }
    DbSet<SupplierUser> SupplierUsers { get; }
    DbSet<ReceivingAssignment> ReceivingAssignments { get; }
    DbSet<BudgetAllocation> BudgetAllocations { get; }
    DbSet<BudgetLedgerEntry> BudgetLedgerEntries { get; }
    DbSet<Requisition> Requisitions { get; }
    DbSet<ApprovalInstance> ApprovalInstances { get; }
    DbSet<ApprovalThreshold> ApprovalThresholds { get; }
    DbSet<Rfq> Rfqs { get; }
    DbSet<Quotation> Quotations { get; }
    DbSet<Award> Awards { get; }
    DbSet<PurchaseOrder> PurchaseOrders { get; }
    DbSet<GoodsReceipt> GoodsReceipts { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<Payment> Payments { get; }
    DbSet<Attachment> Attachments { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<AuditEvent> AuditEvents { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DatabaseFacade Database { get; }
    ChangeTracker ChangeTracker { get; }
    EntityEntry Entry(object entity);
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Takes an update lock on one row until the transaction ends. Call it before loading the row.</summary>
    Task LockAsync<T>(Guid id, CancellationToken ct) where T : Aggregate;

    Task<string> NextReferenceAsync(string prefix, CancellationToken ct);
}

public interface ICurrentUser
{
    Guid UserId { get; }
    string DisplayName { get; }
    bool IsSystem { get; }
    IReadOnlySet<string> Roles { get; }
    IReadOnlySet<string> Permissions { get; }
    Guid? DepartmentId { get; }
    Guid? SupplierId { get; }
    IReadOnlySet<Guid> ManagedDepartmentIds { get; }
    IReadOnlySet<Guid> ReceivingDepartmentIds { get; }
    string CorrelationId { get; }
    string? IdempotencyKey { get; }

    bool Can(string permission) => Permissions.Contains(permission);
    bool Is(string role) => Roles.Contains(role);
}

public interface ICommandRunner
{
    /// <summary>Runs the action in one transaction, joining the ambient one if there is one.</summary>
    Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken ct);

    /// <summary>
    /// As <see cref="RunAsync{T}"/>, but an identical retry returns the first result and a retry
    /// with the same key and a different payload is refused.
    /// </summary>
    Task<T> RunIdempotentAsync<T>(string operation, object request, Func<Task<T>> action, CancellationToken ct);
}

public interface IFileStore
{
    Task<string> SaveAsync(byte[] content, CancellationToken ct);
    Task<Stream> OpenAsync(string storageKey, CancellationToken ct);
    Task DeleteAsync(string storageKey, CancellationToken ct);
}

/// <summary>Wakes the outbox dispatcher after a commit so notifications do not wait for the next poll.</summary>
public interface IOutboxSignal
{
    void Pulse();
}

public interface INotificationPusher
{
    Task PushAsync(Guid userId, NotificationPayload payload, CancellationToken ct);
}

public sealed record NotificationPayload(Guid Id, string Title, string Message, string Link, DateTimeOffset CreatedAt);
