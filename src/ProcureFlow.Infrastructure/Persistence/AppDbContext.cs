using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using ProcureFlow.Application.Common;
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

namespace ProcureFlow.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IAppDbContext
{
    public const string ReferenceSequence = "DocumentReference";

    /// <summary>The database refuses changes to these tables too, so history survives a bug or a stray query.</summary>
    internal static string AppendOnlyTrigger(string table) => $"TR_{table}_AppendOnly";

    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<FiscalYear> FiscalYears => Set<FiscalYear>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierUser> SupplierUsers => Set<SupplierUser>();
    public DbSet<ReceivingAssignment> ReceivingAssignments => Set<ReceivingAssignment>();
    public DbSet<BudgetAllocation> BudgetAllocations => Set<BudgetAllocation>();
    public DbSet<BudgetLedgerEntry> BudgetLedgerEntries => Set<BudgetLedgerEntry>();
    public DbSet<Requisition> Requisitions => Set<Requisition>();
    public DbSet<ApprovalInstance> ApprovalInstances => Set<ApprovalInstance>();
    public DbSet<ApprovalThreshold> ApprovalThresholds => Set<ApprovalThreshold>();
    public DbSet<Rfq> Rfqs => Set<Rfq>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<Award> Awards => Set<Award>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    EntityEntry IAppDbContext.Entry(object entity) => Entry(entity);

    public async Task LockAsync<T>(Guid id, CancellationToken ct) where T : Aggregate
    {
        if (Database.CurrentTransaction is null) throw new InvalidOperationException("Row locks need an open transaction.");
        var table = Model.FindEntityType(typeof(T))!.GetTableName()!;
#pragma warning disable EF1002 // The table name comes from the EF model, never from input.
        await Database.ExecuteSqlRawAsync($"SELECT 1 FROM [{table}] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {{0}}", [id], ct);
#pragma warning restore EF1002
    }

    public async Task<string> NextReferenceAsync(string prefix, CancellationToken ct)
    {
#pragma warning disable EF1002 // The sequence name is a constant.
        var next = await Database.SqlQueryRaw<long>($"SELECT NEXT VALUE FOR [{ReferenceSequence}] AS [Value]").ToListAsync(ct);
#pragma warning restore EF1002
        var year = this.GetService<TimeProvider>().GetUtcNow().ToBusinessDate().Year;
        return $"{prefix}-{year}-{next[0]:D6}";
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        foreach (var entry in ChangeTracker.Entries<IAppendOnly>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException($"{entry.Entity.GetType().Name} is append-only.");
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        configuration.Properties<decimal>().HavePrecision(19, 4);
        configuration.Properties<string>().HaveMaxLength(400);
        foreach (var type in typeof(Entity).Assembly.GetTypes().Where(t => t.IsEnum))
            configuration.Properties(type).HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasSequence<long>(ReferenceSequence).StartsAt(1).IncrementsBy(1);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var type in builder.Model.GetEntityTypes())
        {
            if (typeof(Entity).IsAssignableFrom(type.ClrType))
            {
                // Ids are assigned in the domain. Without this EF would treat new children as existing rows.
                builder.Entity(type.ClrType).Property(nameof(Entity.Id)).ValueGeneratedNever();
            }
            if (typeof(Aggregate).IsAssignableFrom(type.ClrType))
                builder.Entity(type.ClrType).Property(nameof(Aggregate.RowVersion)).IsRowVersion();
            if (typeof(IAppendOnly).IsAssignableFrom(type.ClrType))
                builder.Entity(type.ClrType).ToTable(t => t.HasTrigger(AppendOnlyTrigger(type.GetTableName()!)));
        }
    }
}
