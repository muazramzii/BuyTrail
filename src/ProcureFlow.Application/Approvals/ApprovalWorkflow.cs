using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.Application.Approvals;

/// <summary>Reacts to a decision on one document type. Runs in the same transaction as the decision.</summary>
public interface IApprovalHandler
{
    bool Handles(ApprovalDocumentType type);
    Task OnDecidedAsync(ApprovalInstance approval, ApprovalDecisionKind kind, string? reason, CancellationToken ct);
    string LinkFor(ApprovalInstance approval);
}

public sealed record ApprovalSubject(
    ApprovalDocumentType Type, Guid DocumentId, string Reference, string Title, decimal Amount,
    Guid DepartmentId, Guid? RequesterId, string Link);

public sealed class ApprovalWorkflow(UseCase uc)
{
    /// <summary>Opens an approval round with the standard steps plus any configured amount thresholds.</summary>
    public async Task<ApprovalInstance> StartAsync(ApprovalSubject subject, CancellationToken ct)
    {
        var steps = new List<ApprovalStepPlan>();
        switch (subject.Type)
        {
            case ApprovalDocumentType.Requisition:
                steps.Add(await ManagerStepAsync(subject, "Department approval", ct));
                steps.Add(new ApprovalStepPlan("Budget review", Roles.FinanceOfficer, null));
                break;
            case ApprovalDocumentType.Award:
                steps.Add(await ManagerStepAsync(subject, "Award approval", ct));
                break;
            case ApprovalDocumentType.PurchaseOrder:
            case ApprovalDocumentType.PurchaseOrderAmendment:
                steps.Add(new ApprovalStepPlan("Order and budget review", Roles.FinanceOfficer, null));
                break;
            case ApprovalDocumentType.Payment:
                steps.Add(new ApprovalStepPlan("Payment approval", Roles.FinanceManager, null));
                break;
        }

        // Amendments follow the thresholds set for purchase orders.
        var type = subject.Type == ApprovalDocumentType.PurchaseOrderAmendment ? ApprovalDocumentType.PurchaseOrder : subject.Type;
        var thresholds = await uc.Db.ApprovalThresholds
            .Where(t => t.IsActive && t.DocumentType == type && subject.Amount >= t.MinimumAmount)
            .OrderBy(t => t.MinimumAmount).ToListAsync(ct);
        steps.AddRange(thresholds.Where(t => steps.All(s => s.Role != t.Role))
            .Select(t => new ApprovalStepPlan(t.StepName, t.Role, null)));

        var approval = new ApprovalInstance(subject.Type, subject.DocumentId, subject.Reference, subject.Title, subject.Amount,
            subject.DepartmentId, uc.User.UserId, subject.RequesterId, steps, uc.Now);
        uc.Db.ApprovalInstances.Add(approval);
        NotifyCurrentStep(approval, subject.Link);
        return approval;
    }

    public void NotifyCurrentStep(ApprovalInstance approval, string link)
    {
        if (approval.CurrentStep is not { } step) return;
        var title = $"{step.Name} needed";
        var message = $"{approval.DocumentReference} \"{approval.Title}\" for {Money.Format(approval.Amount)} is waiting for you.";
        if (step.AssigneeId is { } assignee) uc.Notify.Users([assignee], title, message, "/approvals");
        else uc.Notify.Role(step.Role, title, message, "/approvals");
    }

    public async Task CancelOpenAsync(Guid documentId, CancellationToken ct)
    {
        var open = await uc.Db.ApprovalInstances.Include(a => a.Steps)
            .Where(a => a.DocumentId == documentId && a.Status == ApprovalStatus.Pending).ToListAsync(ct);
        foreach (var approval in open) approval.Cancel(uc.Now);
    }

    private async Task<ApprovalStepPlan> ManagerStepAsync(ApprovalSubject subject, string name, CancellationToken ct)
    {
        var department = await uc.Db.Departments.AsNoTracking().FirstAsync(d => d.Id == subject.DepartmentId, ct);
        var approver = PickApprover(department, subject.RequesterId, uc.User.UserId)
            ?? throw Fail.Rule("approval.no_approver",
                $"{department.Name} has no approver other than the requester. Ask an administrator to assign a manager or alternate approver.");
        return new ApprovalStepPlan(name, Roles.DepartmentManager, approver);
    }

    private static Guid? PickApprover(Department department, Guid? requesterId, Guid initiatorId) =>
        new[] { department.ManagerId, department.AlternateApproverId }
            .FirstOrDefault(id => id is not null && id != requesterId && id != initiatorId);
}
