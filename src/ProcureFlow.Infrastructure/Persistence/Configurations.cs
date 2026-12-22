using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Platform;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.Infrastructure.Persistence;

internal static class Mapping
{
    public const int LongText = 4000;

    /// <summary>Reference to a user without a navigation property, so the domain stays free of Identity types.</summary>
    public static void HasUser<T>(this EntityTypeBuilder<T> b, string property) where T : class =>
        b.HasOne<AppUser>().WithMany().HasForeignKey(property).OnDelete(DeleteBehavior.Restrict);

    public static void Unlimited<T>(this EntityTypeBuilder<T> b, params string[] properties) where T : class
    {
        foreach (var p in properties) b.Property(p).HasMaxLength(-1);
    }
}

internal sealed class MasterDataConfiguration :
    IEntityTypeConfiguration<AppUser>, IEntityTypeConfiguration<Department>, IEntityTypeConfiguration<CostCentre>, IEntityTypeConfiguration<Category>,
    IEntityTypeConfiguration<Unit>, IEntityTypeConfiguration<FiscalYear>, IEntityTypeConfiguration<Supplier>, IEntityTypeConfiguration<SupplierCategory>,
    IEntityTypeConfiguration<SupplierUser>, IEntityTypeConfiguration<ReceivingAssignment>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.Property(u => u.DisplayName).HasMaxLength(150);
        b.Property(u => u.PasswordHash).HasMaxLength(500);
        b.Property(u => u.SecurityStamp).HasMaxLength(100);
        b.Property(u => u.ConcurrencyStamp).HasMaxLength(100);
        b.HasOne<Department>().WithMany().HasForeignKey(u => u.DepartmentId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Department> b)
    {
        b.Property(d => d.Code).HasMaxLength(20);
        b.Property(d => d.Name).HasMaxLength(100);
        b.HasIndex(d => d.Code).IsUnique();
        b.HasUser(nameof(Department.ManagerId));
        b.HasUser(nameof(Department.AlternateApproverId));
    }

    public void Configure(EntityTypeBuilder<CostCentre> b)
    {
        b.Property(c => c.Code).HasMaxLength(20);
        b.Property(c => c.Name).HasMaxLength(100);
        b.HasIndex(c => c.Code).IsUnique();
        b.HasOne(c => c.Department).WithMany().HasForeignKey(c => c.DepartmentId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.Property(c => c.Code).HasMaxLength(20);
        b.Property(c => c.Name).HasMaxLength(100);
        b.HasIndex(c => c.Code).IsUnique();
    }

    public void Configure(EntityTypeBuilder<Unit> b)
    {
        b.Property(u => u.Code).HasMaxLength(20);
        b.Property(u => u.Name).HasMaxLength(100);
        b.HasIndex(u => u.Code).IsUnique();
    }

    public void Configure(EntityTypeBuilder<FiscalYear> b)
    {
        b.HasIndex(f => f.Year).IsUnique();
        b.HasAlternateKey(f => f.Year);
        b.ToTable(t => t.HasCheckConstraint("CK_FiscalYears_Dates", "[EndDate] > [StartDate]"));
    }

    public void Configure(EntityTypeBuilder<Supplier> b)
    {
        b.Property(s => s.Code).HasMaxLength(20);
        b.Property(s => s.Name).HasMaxLength(200);
        b.Property(s => s.RegistrationNo).HasMaxLength(50);
        b.Property(s => s.Address).HasMaxLength(500);
        b.HasIndex(s => s.Code).IsUnique();
        b.HasIndex(s => s.RegistrationNo).IsUnique();
        b.HasMany(s => s.Categories).WithOne().HasForeignKey(c => c.SupplierId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<SupplierCategory> b)
    {
        b.ToTable("SupplierCategories").HasKey(c => new { c.SupplierId, c.CategoryId });
        b.HasOne<Category>().WithMany().HasForeignKey(c => c.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SupplierUser> b)
    {
        b.HasKey(s => s.UserId);
        b.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(s => s.Supplier).WithMany().HasForeignKey(s => s.SupplierId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ReceivingAssignment> b)
    {
        b.HasKey(a => new { a.UserId, a.DepartmentId });
        b.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Department>().WithMany().HasForeignKey(a => a.DepartmentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BudgetConfiguration : IEntityTypeConfiguration<BudgetAllocation>, IEntityTypeConfiguration<BudgetLedgerEntry>
{
    public void Configure(EntityTypeBuilder<BudgetAllocation> b)
    {
        b.HasIndex(x => new { x.FiscalYear, x.DepartmentId, x.CategoryId }).IsUnique();
        b.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYear).HasPrincipalKey(f => f.Year).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Ledger).WithOne().HasForeignKey(e => e.BudgetAllocationId).OnDelete(DeleteBehavior.Restrict);
        b.Ignore(x => x.Available);
        // Last line of defence behind the domain rules and row locks.
        b.ToTable(t => t.HasCheckConstraint("CK_BudgetAllocations_NoNegativeBalance",
            "[Allocated] >= 0 AND [Reserved] >= 0 AND [Committed] >= 0 AND [Spent] >= 0 AND [Allocated] - [Reserved] - [Committed] - [Spent] >= 0"));
    }

    public void Configure(EntityTypeBuilder<BudgetLedgerEntry> b)
    {
        b.ToTable("BudgetLedgerEntries");
        b.Property(e => e.Sequence).UseIdentityColumn();
        b.Property(e => e.Note).HasMaxLength(1000);
        b.HasIndex(e => new { e.BudgetAllocationId, e.Sequence });
        b.HasIndex(e => e.DocumentId);
        b.HasUser(nameof(BudgetLedgerEntry.ActorId));
    }
}

internal sealed class RequisitionConfiguration :
    IEntityTypeConfiguration<Requisition>, IEntityTypeConfiguration<RequisitionLine>, IEntityTypeConfiguration<RequisitionSnapshot>
{
    public void Configure(EntityTypeBuilder<Requisition> b)
    {
        b.Property(r => r.Reference).HasMaxLength(30);
        b.Property(r => r.Title).HasMaxLength(200);
        b.Property(r => r.Justification).HasMaxLength(2000);
        b.Property(r => r.StatusReason).HasMaxLength(1000);
        b.HasIndex(r => r.Reference).IsUnique();
        b.HasIndex(r => new { r.Status, r.DepartmentId, r.CreatedAt });
        b.HasIndex(r => new { r.RequesterId, r.CreatedAt });
        b.HasUser(nameof(Requisition.RequesterId));
        b.HasOne(r => r.Department).WithMany().HasForeignKey(r => r.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.CostCentre).WithMany().HasForeignKey(r => r.CostCentreId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.BudgetAllocation).WithMany().HasForeignKey(r => r.BudgetAllocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.RequisitionId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(r => r.Snapshots).WithOne().HasForeignKey(s => s.RequisitionId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("CK_Requisitions_Reserved", "[ReservedAmount] >= 0"));
    }

    public void Configure(EntityTypeBuilder<RequisitionLine> b)
    {
        b.ToTable("RequisitionLines");
        b.Property(l => l.Specification).HasMaxLength(1000);
        b.HasIndex(l => new { l.RequisitionId, l.LineNo }).IsUnique();
        b.HasOne(l => l.Unit).WithMany().HasForeignKey(l => l.UnitId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RequisitionSnapshot> b)
    {
        b.ToTable("RequisitionSnapshots");
        b.Unlimited(nameof(RequisitionSnapshot.Json));
        b.HasIndex(s => new { s.RequisitionId, s.RevisionNo }).IsUnique();
    }
}

internal sealed class ApprovalConfiguration :
    IEntityTypeConfiguration<ApprovalInstance>, IEntityTypeConfiguration<ApprovalStep>, IEntityTypeConfiguration<ApprovalDecision>, IEntityTypeConfiguration<ApprovalThreshold>
{
    public void Configure(EntityTypeBuilder<ApprovalInstance> b)
    {
        b.Property(a => a.DocumentReference).HasMaxLength(30);
        b.HasIndex(a => a.DocumentId);
        b.HasIndex(a => new { a.Status, a.DocumentType, a.CreatedAt });
        // One open round per document, whatever the caller does.
        b.HasIndex(a => a.DocumentId, "UX_ApprovalInstances_OpenPerDocument").IsUnique().HasFilter("[Status] = 'Pending'");
        b.HasOne<Department>().WithMany().HasForeignKey(a => a.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(ApprovalInstance.InitiatorId));
        b.HasUser(nameof(ApprovalInstance.RequesterId));
        b.HasMany(a => a.Steps).WithOne().HasForeignKey(s => s.ApprovalInstanceId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(a => a.Decisions).WithOne().HasForeignKey(d => d.ApprovalInstanceId).OnDelete(DeleteBehavior.Restrict);
        b.Ignore(a => a.CurrentStep);
    }

    public void Configure(EntityTypeBuilder<ApprovalStep> b)
    {
        b.ToTable("ApprovalSteps");
        b.Property(s => s.Name).HasMaxLength(100);
        b.Property(s => s.Role).HasMaxLength(50);
        b.HasIndex(s => new { s.ApprovalInstanceId, s.Order }).IsUnique();
        b.HasIndex(s => new { s.Status, s.Role, s.AssigneeId });
        b.HasUser(nameof(ApprovalStep.AssigneeId));
    }

    public void Configure(EntityTypeBuilder<ApprovalDecision> b)
    {
        b.ToTable("ApprovalDecisions");
        b.Property(d => d.StepName).HasMaxLength(100);
        b.Property(d => d.Reason).HasMaxLength(1000);
        b.HasOne<ApprovalStep>().WithMany().HasForeignKey(d => d.ApprovalStepId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(ApprovalDecision.ActorId));
    }

    public void Configure(EntityTypeBuilder<ApprovalThreshold> b)
    {
        b.Property(t => t.Role).HasMaxLength(50);
        b.Property(t => t.StepName).HasMaxLength(100);
        b.HasIndex(t => new { t.DocumentType, t.MinimumAmount });
    }
}

internal sealed class SourcingConfiguration :
    IEntityTypeConfiguration<Rfq>, IEntityTypeConfiguration<RfqLine>, IEntityTypeConfiguration<RfqInvitation>, IEntityTypeConfiguration<Quotation>,
    IEntityTypeConfiguration<QuotationVersion>, IEntityTypeConfiguration<QuotationLine>, IEntityTypeConfiguration<QuotationScore>, IEntityTypeConfiguration<Award>
{
    public void Configure(EntityTypeBuilder<Rfq> b)
    {
        b.ToTable("RFQs");
        b.Property(r => r.Reference).HasMaxLength(30);
        b.Property(r => r.Title).HasMaxLength(200);
        b.Property(r => r.Terms).HasMaxLength(Mapping.LongText);
        b.Property(r => r.StatusReason).HasMaxLength(1000);
        b.Ignore(r => r.Weights);
        b.HasIndex(r => r.Reference).IsUnique();
        b.HasIndex(r => new { r.Status, r.DepartmentId, r.CreatedAt });
        b.HasIndex(r => new { r.Status, r.Deadline });
        b.HasIndex(r => r.RequisitionId).IsUnique().HasFilter("[Status] <> 'Cancelled'");
        b.HasOne(r => r.Requisition).WithMany().HasForeignKey(r => r.RequisitionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Department).WithMany().HasForeignKey(r => r.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(Rfq.CreatedById));
        b.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.RfqId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(r => r.Invitations).WithOne().HasForeignKey(i => i.RfqId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(r => r.Scores).WithOne().HasForeignKey(s => s.RfqId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<RfqLine> b)
    {
        b.ToTable("RFQLines");
        b.Property(l => l.Specification).HasMaxLength(1000);
        b.HasIndex(l => new { l.RfqId, l.LineNo }).IsUnique();
        b.HasOne(l => l.Unit).WithMany().HasForeignKey(l => l.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RequisitionLine>().WithMany().HasForeignKey(l => l.RequisitionLineId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RfqInvitation> b)
    {
        b.ToTable("RFQInvitations");
        b.HasIndex(i => new { i.RfqId, i.SupplierId }).IsUnique();
        b.HasOne(i => i.Supplier).WithMany().HasForeignKey(i => i.SupplierId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Quotation> b)
    {
        b.Property(q => q.Reference).HasMaxLength(30);
        b.Ignore(q => q.CurrentVersion);
        b.HasIndex(q => q.Reference).IsUnique();
        b.HasIndex(q => new { q.RfqId, q.SupplierId }).IsUnique();
        b.HasOne(q => q.Rfq).WithMany().HasForeignKey(q => q.RfqId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(q => q.Supplier).WithMany().HasForeignKey(q => q.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(q => q.Versions).WithOne().HasForeignKey(v => v.QuotationId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<QuotationVersion> b)
    {
        b.ToTable("QuotationVersions");
        b.Property(v => v.Terms).HasMaxLength(Mapping.LongText);
        b.HasIndex(v => new { v.QuotationId, v.VersionNo }).IsUnique();
        b.HasUser(nameof(QuotationVersion.SubmittedById));
        b.HasMany(v => v.Lines).WithOne().HasForeignKey(l => l.QuotationVersionId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<QuotationLine> b)
    {
        b.ToTable("QuotationLines");
        b.HasIndex(l => new { l.QuotationVersionId, l.LineNo }).IsUnique();
        b.HasOne(l => l.RfqLine).WithMany().HasForeignKey(l => l.RfqLineId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<QuotationScore> b)
    {
        b.ToTable("QuotationScores");
        b.HasIndex(s => new { s.RfqId, s.QuotationId }).IsUnique();
        b.HasOne<Quotation>().WithMany().HasForeignKey(s => s.QuotationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<QuotationVersion>().WithMany().HasForeignKey(s => s.QuotationVersionId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<Award> b)
    {
        b.Property(a => a.Reason).HasMaxLength(2000);
        b.Property(a => a.StatusReason).HasMaxLength(1200);
        b.HasIndex(a => a.RfqId, "UX_Awards_ActivePerRfq").IsUnique().HasFilter("[Status] IN ('PendingApproval', 'Approved')");
        b.HasOne(a => a.Rfq).WithMany().HasForeignKey(a => a.RfqId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.Quotation).WithMany().HasForeignKey(a => a.QuotationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.QuotationVersion).WithMany().HasForeignKey(a => a.QuotationVersionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.Supplier).WithMany().HasForeignKey(a => a.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(Award.CreatedById));
    }
}

internal sealed class PurchasingConfiguration :
    IEntityTypeConfiguration<PurchaseOrder>, IEntityTypeConfiguration<PurchaseOrderVersion>, IEntityTypeConfiguration<PurchaseOrderLine>,
    IEntityTypeConfiguration<GoodsReceipt>, IEntityTypeConfiguration<GoodsReceiptLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> b)
    {
        b.Property(o => o.Reference).HasMaxLength(30);
        b.Property(o => o.Title).HasMaxLength(200);
        b.Property(o => o.StatusReason).HasMaxLength(1000);
        b.Ignore(o => o.Current);
        b.Ignore(o => o.PendingAmendment);
        b.HasIndex(o => o.Reference).IsUnique();
        b.HasIndex(o => new { o.Status, o.DepartmentId, o.CreatedAt });
        b.HasIndex(o => new { o.SupplierId, o.Status });
        b.HasIndex(o => o.RfqId, "UX_PurchaseOrders_ActivePerRfq").IsUnique().HasFilter("[Status] <> 'Cancelled'");
        b.HasOne(o => o.Award).WithMany().HasForeignKey(o => o.AwardId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.Rfq).WithMany().HasForeignKey(o => o.RfqId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.Requisition).WithMany().HasForeignKey(o => o.RequisitionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.Supplier).WithMany().HasForeignKey(o => o.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.Department).WithMany().HasForeignKey(o => o.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.BudgetAllocation).WithMany().HasForeignKey(o => o.BudgetAllocationId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(PurchaseOrder.CreatedById));
        b.HasMany(o => o.Versions).WithOne().HasForeignKey(v => v.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("CK_PurchaseOrders_Commitment", "[OutstandingCommitment] >= 0 AND [PaidAmount] >= 0"));
    }

    public void Configure(EntityTypeBuilder<PurchaseOrderVersion> b)
    {
        b.ToTable("PurchaseOrderVersions");
        b.Property(v => v.ChangeReason).HasMaxLength(1000);
        b.Property(v => v.SupplierAddress).HasMaxLength(500);
        b.Property(v => v.DeliveryAddress).HasMaxLength(500);
        b.Property(v => v.Terms).HasMaxLength(Mapping.LongText);
        b.HasIndex(v => new { v.PurchaseOrderId, v.VersionNo }).IsUnique();
        b.HasUser(nameof(PurchaseOrderVersion.CreatedById));
        b.HasMany(v => v.Lines).WithOne().HasForeignKey(l => l.PurchaseOrderVersionId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<PurchaseOrderLine> b)
    {
        b.ToTable("PurchaseOrderLines");
        b.Property(l => l.Specification).HasMaxLength(1000);
        b.HasIndex(l => new { l.PurchaseOrderVersionId, l.LineNo }).IsUnique();
        b.HasOne(l => l.Unit).WithMany().HasForeignKey(l => l.UnitId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<GoodsReceipt> b)
    {
        b.Property(g => g.Reference).HasMaxLength(30);
        b.Property(g => g.DeliveryNoteNo).HasMaxLength(100);
        b.Property(g => g.Notes).HasMaxLength(2000);
        b.Property(g => g.ReversalReason).HasMaxLength(1000);
        b.HasIndex(g => g.Reference).IsUnique();
        b.HasIndex(g => new { g.PurchaseOrderId, g.Status });
        b.HasIndex(g => new { g.Status, g.CreatedAt });
        b.HasOne(g => g.PurchaseOrder).WithMany().HasForeignKey(g => g.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(GoodsReceipt.CreatedById));
        b.HasUser(nameof(GoodsReceipt.PostedById));
        b.HasUser(nameof(GoodsReceipt.ReversedById));
        b.HasMany(g => g.Lines).WithOne().HasForeignKey(l => l.GoodsReceiptId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<GoodsReceiptLine> b)
    {
        b.ToTable("GoodsReceiptLines", t => t.HasCheckConstraint("CK_GoodsReceiptLines_Quantities", "[AcceptedQuantity] >= 0 AND [RejectedQuantity] >= 0"));
        b.Property(l => l.RejectionReason).HasMaxLength(500);
        b.HasIndex(l => new { l.GoodsReceiptId, l.LineNo }).IsUnique();
    }
}

internal sealed class InvoicingConfiguration :
    IEntityTypeConfiguration<Invoice>, IEntityTypeConfiguration<InvoiceLine>, IEntityTypeConfiguration<InvoiceMatchResult>, IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.Property(i => i.Reference).HasMaxLength(30);
        b.Property(i => i.SupplierInvoiceNo).HasMaxLength(60);
        b.Property(i => i.NormalizedInvoiceNo).HasMaxLength(60);
        b.Property(i => i.StatusReason).HasMaxLength(Mapping.LongText);
        b.Property(i => i.VarianceAcceptedReason).HasMaxLength(1000);
        b.Ignore(i => i.OutstandingAmount);
        b.HasIndex(i => i.Reference).IsUnique();
        b.HasIndex(i => new { i.SupplierId, i.NormalizedInvoiceNo }).IsUnique();
        b.HasIndex(i => new { i.PurchaseOrderId, i.Status });
        b.HasIndex(i => new { i.Status, i.CreatedAt });
        b.HasOne(i => i.PurchaseOrder).WithMany().HasForeignKey(i => i.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(i => i.Supplier).WithMany().HasForeignKey(i => i.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(Invoice.CreatedById));
        b.HasUser(nameof(Invoice.VarianceAcceptedById));
        b.HasUser(nameof(Invoice.PaymentApprovedById));
        b.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(i => i.MatchResults).WithOne().HasForeignKey(m => m.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("CK_Invoices_Paid", "[PaidAmount] >= 0 AND [PaidAmount] <= [Total]"));
    }

    public void Configure(EntityTypeBuilder<InvoiceLine> b)
    {
        b.ToTable("InvoiceLines");
        b.HasIndex(l => new { l.InvoiceId, l.LineNo }).IsUnique();
    }

    public void Configure(EntityTypeBuilder<InvoiceMatchResult> b)
    {
        b.ToTable("InvoiceMatchResults");
        b.HasIndex(m => new { m.InvoiceId, m.RunNo });
    }

    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable(t => t.HasCheckConstraint("CK_Payments_Amount", "[Amount] > 0"));
        b.Property(p => p.Reference).HasMaxLength(30);
        b.Property(p => p.Method).HasMaxLength(50);
        b.Property(p => p.ExternalReference).HasMaxLength(100);
        b.Property(p => p.Notes).HasMaxLength(1000);
        b.HasIndex(p => p.Reference).IsUnique();
        b.HasIndex(p => p.ExternalReference).IsUnique();
        b.HasIndex(p => p.PaidOn);
        b.HasOne(p => p.Invoice).WithMany().HasForeignKey(p => p.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasUser(nameof(Payment.RecordedById));
    }
}

internal sealed class PlatformConfiguration :
    IEntityTypeConfiguration<Attachment>, IEntityTypeConfiguration<Notification>, IEntityTypeConfiguration<AuditEvent>, IEntityTypeConfiguration<OutboxMessage>,
    IEntityTypeConfiguration<IdempotencyRecord>, IEntityTypeConfiguration<UserSession>, IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<Attachment> b)
    {
        b.Property(a => a.FileName).HasMaxLength(200);
        b.Property(a => a.ContentType).HasMaxLength(100);
        b.Property(a => a.Sha256).HasMaxLength(64);
        b.Property(a => a.StorageKey).HasMaxLength(100);
        b.HasIndex(a => new { a.OwnerType, a.OwnerId });
        b.HasUser(nameof(Attachment.UploadedById));
    }

    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.Property(n => n.Title).HasMaxLength(150);
        b.Property(n => n.Message).HasMaxLength(Mapping.LongText);
        b.HasIndex(n => new { n.OutboxMessageId, n.UserId }).IsUnique();
        b.HasIndex(n => new { n.UserId, n.ReadAt, n.CreatedAt });
        b.HasOne<OutboxMessage>().WithMany().HasForeignKey(n => n.OutboxMessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AppUser>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<AuditEvent> b)
    {
        b.ToTable("AuditEvents");
        b.Property(e => e.Sequence).UseIdentityColumn();
        b.Property(e => e.Action).HasMaxLength(100);
        b.Property(e => e.EntityType).HasMaxLength(60);
        b.Property(e => e.EntityReference).HasMaxLength(260);
        b.Property(e => e.CorrelationId).HasMaxLength(64);
        b.Unlimited(nameof(AuditEvent.ChangesJson), nameof(AuditEvent.Reason));
        b.HasIndex(e => e.Sequence).IsUnique();
        b.HasIndex(e => new { e.EntityId, e.Sequence });
        b.HasIndex(e => e.OccurredAt);
        b.HasIndex(e => e.CorrelationId);
    }

    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.Property(m => m.Sequence).UseIdentityColumn();
        b.Property(m => m.Type).HasMaxLength(60);
        b.Property(m => m.LastError).HasMaxLength(1000);
        b.Unlimited(nameof(OutboxMessage.PayloadJson));
        b.HasIndex(m => new { m.NextAttemptAt, m.Sequence }).HasFilter("[ProcessedAt] IS NULL");
    }

    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.Property(r => r.Operation).HasMaxLength(60);
        b.Property(r => r.Key).HasMaxLength(100);
        b.Property(r => r.RequestHash).HasMaxLength(64);
        b.Unlimited(nameof(IdempotencyRecord.ResponseJson));
        b.HasIndex(r => new { r.ActorId, r.Operation, r.Key }, CommandRunner.IdempotencyIndex).IsUnique();
        b.HasIndex(r => r.CreatedAt);
        b.HasUser(nameof(IdempotencyRecord.ActorId));
    }

    public void Configure(EntityTypeBuilder<UserSession> b)
    {
        b.Property(s => s.UserAgent).HasMaxLength(300);
        b.HasIndex(s => new { s.UserId, s.RevokedAt });
        b.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(s => s.Tokens).WithOne(t => t.Session).HasForeignKey(t => t.SessionId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.Property(t => t.TokenHash).HasMaxLength(64);
        b.HasIndex(t => t.TokenHash).IsUnique();
    }
}
