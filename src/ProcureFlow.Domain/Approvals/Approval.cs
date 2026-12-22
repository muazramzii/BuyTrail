using ProcureFlow.Domain.Common;

namespace ProcureFlow.Domain.Approvals;

public enum ApprovalDocumentType { Requisition, Award, PurchaseOrder, PurchaseOrderAmendment, Payment }
public enum ApprovalStatus { Pending, Approved, Rejected, Returned, Cancelled }
public enum ApprovalStepStatus { Waiting, Pending, Approved, Rejected, Returned, Cancelled }
public enum ApprovalDecisionKind { Approve, Reject, Return }

public sealed record ApprovalStepPlan(string Name, string Role, Guid? AssigneeId);

public sealed record ApprovalActor(Guid UserId, IReadOnlySet<string> Roles);

/// <summary>One approval round for one document. The document itself owns the resulting transition.</summary>
public sealed class ApprovalInstance : Aggregate
{
    private readonly List<ApprovalStep> _steps = [];
    private readonly List<ApprovalDecision> _decisions = [];

    private ApprovalInstance() { }

    public ApprovalInstance(ApprovalDocumentType documentType, Guid documentId, string documentReference, string title,
        decimal amount, Guid? departmentId, Guid initiatorId, Guid? requesterId,
        IReadOnlyList<ApprovalStepPlan> steps, DateTimeOffset now)
    {
        if (steps.Count == 0) throw new InvalidOperationException("An approval needs at least one step.");
        DocumentType = documentType;
        DocumentId = documentId;
        DocumentReference = documentReference;
        Title = title;
        Amount = amount;
        DepartmentId = departmentId;
        InitiatorId = initiatorId;
        RequesterId = requesterId;
        CreatedAt = now;
        _steps.AddRange(steps.Select((s, i) => new ApprovalStep(Id, i + 1, s)));
        _steps[0].Activate(now);
    }

    public ApprovalDocumentType DocumentType { get; private set; }
    public Guid DocumentId { get; private set; }
    public string DocumentReference { get; private set; } = "";
    public string Title { get; private set; } = "";
    public decimal Amount { get; private set; }
    public Guid? DepartmentId { get; private set; }

    /// <summary>Who sent the document for approval.</summary>
    public Guid InitiatorId { get; private set; }

    /// <summary>Who originally raised the need. Neither this person nor the initiator may approve.</summary>
    public Guid? RequesterId { get; private set; }
    public ApprovalStatus Status { get; private set; } = ApprovalStatus.Pending;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public IReadOnlyCollection<ApprovalStep> Steps => _steps;
    public IReadOnlyCollection<ApprovalDecision> Decisions => _decisions;

    public ApprovalStep? CurrentStep => _steps.OrderBy(s => s.Order).FirstOrDefault(s => s.Status == ApprovalStepStatus.Pending);

    /// <summary>Returns null when the actor may decide the current step, otherwise the reason they may not.</summary>
    public string? DenyReason(ApprovalActor actor)
    {
        if (Status != ApprovalStatus.Pending || CurrentStep is not { } step) return "This approval is already complete.";
        if (actor.UserId == InitiatorId || actor.UserId == RequesterId) return "You cannot approve your own request.";
        if (!actor.Roles.Contains(step.Role)) return "You do not hold the role this step needs.";
        if (step.AssigneeId is { } assignee && assignee != actor.UserId) return "This step is assigned to someone else.";
        if (_decisions.Any(d => d.ActorId == actor.UserId)) return "You already decided an earlier step of this approval.";
        return null;
    }

    public void Decide(ApprovalActor actor, ApprovalDecisionKind kind, string? reason, DateTimeOffset now)
    {
        if (Status != ApprovalStatus.Pending) throw Fail.Conflict("invalid_transition", "This approval is already complete.");
        if (DenyReason(actor) is { } deny) throw Fail.Forbidden(deny, "approval.denied");
        if (kind != ApprovalDecisionKind.Approve && string.IsNullOrWhiteSpace(reason))
            throw Fail.Validation("reason", "Give a reason so the submitter knows what to change.");
        if (reason?.Length > 1000) throw Fail.Validation("reason", "Reason must be 1000 characters or fewer.");

        var step = CurrentStep!;
        _decisions.Add(new ApprovalDecision(Id, step.Id, step.Name, actor.UserId, kind, reason?.Trim(), now));
        switch (kind)
        {
            case ApprovalDecisionKind.Approve:
                step.Complete(ApprovalStepStatus.Approved, now);
                var next = _steps.OrderBy(s => s.Order).FirstOrDefault(s => s.Status == ApprovalStepStatus.Waiting);
                if (next is null) Finish(ApprovalStatus.Approved, now);
                else next.Activate(now);
                break;
            case ApprovalDecisionKind.Reject:
                step.Complete(ApprovalStepStatus.Rejected, now);
                Finish(ApprovalStatus.Rejected, now);
                break;
            default:
                step.Complete(ApprovalStepStatus.Returned, now);
                Finish(ApprovalStatus.Returned, now);
                break;
        }
    }

    public void Cancel(DateTimeOffset now)
    {
        if (Status == ApprovalStatus.Pending) Finish(ApprovalStatus.Cancelled, now);
    }

    public void Reassign(Guid fromUserId, Guid? toUserId)
    {
        foreach (var step in _steps.Where(s => s.AssigneeId == fromUserId && s.Status is (ApprovalStepStatus.Pending or ApprovalStepStatus.Waiting)))
            step.Reassign(toUserId);
    }

    private void Finish(ApprovalStatus status, DateTimeOffset now)
    {
        Status = status;
        CompletedAt = now;
        foreach (var step in _steps.Where(s => s.Status is ApprovalStepStatus.Waiting or ApprovalStepStatus.Pending))
            step.Complete(ApprovalStepStatus.Cancelled, now);
    }
}

public sealed class ApprovalStep : Entity
{
    private ApprovalStep() { }

    internal ApprovalStep(Guid instanceId, int order, ApprovalStepPlan plan)
    {
        ApprovalInstanceId = instanceId;
        Order = order;
        Name = plan.Name;
        Role = plan.Role;
        AssigneeId = plan.AssigneeId;
    }

    public Guid ApprovalInstanceId { get; private set; }
    public int Order { get; private set; }
    public string Name { get; private set; } = "";
    public string Role { get; private set; } = "";

    /// <summary>A named approver. Null lets anyone holding the role decide.</summary>
    public Guid? AssigneeId { get; private set; }
    public ApprovalStepStatus Status { get; private set; } = ApprovalStepStatus.Waiting;
    public DateTimeOffset? ActivatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    internal void Activate(DateTimeOffset now) => (Status, ActivatedAt) = (ApprovalStepStatus.Pending, now);
    internal void Complete(ApprovalStepStatus status, DateTimeOffset now) => (Status, CompletedAt) = (status, now);
    internal void Reassign(Guid? userId) => AssigneeId = userId;
}

public sealed class ApprovalDecision : Entity, IAppendOnly
{
    private ApprovalDecision() { }

    internal ApprovalDecision(Guid instanceId, Guid stepId, string stepName, Guid actorId, ApprovalDecisionKind kind, string? reason, DateTimeOffset now)
    {
        ApprovalInstanceId = instanceId;
        ApprovalStepId = stepId;
        StepName = stepName;
        ActorId = actorId;
        Kind = kind;
        Reason = reason;
        DecidedAt = now;
    }

    public Guid ApprovalInstanceId { get; private set; }
    public Guid ApprovalStepId { get; private set; }
    public string StepName { get; private set; } = "";
    public Guid ActorId { get; private set; }
    public ApprovalDecisionKind Kind { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset DecidedAt { get; private set; }
}

/// <summary>Adds an extra approver to a document type once its amount reaches a threshold.</summary>
public sealed class ApprovalThreshold : Aggregate
{
    public ApprovalDocumentType DocumentType { get; set; }
    public decimal MinimumAmount { get; set; }
    public string Role { get; set; } = "";
    public string StepName { get; set; } = "";
    public bool IsActive { get; set; } = true;
}
