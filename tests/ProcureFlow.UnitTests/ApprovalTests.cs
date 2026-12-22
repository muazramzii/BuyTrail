using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.UnitTests;

public sealed class ApprovalTests
{
    private static readonly Guid Requester = Guid.NewGuid();
    private static readonly Guid Manager = Guid.NewGuid();
    private static readonly Guid Finance = Guid.NewGuid();

    private static ApprovalInstance Approval() => new(ApprovalDocumentType.Requisition, Guid.NewGuid(), "REQ-1", "Laptops", 100, Guid.NewGuid(), Requester, Requester,
        [new ApprovalStepPlan("Department", Roles.DepartmentManager, Manager), new ApprovalStepPlan("Budget", Roles.FinanceOfficer, null)], Documents.Now);

    private static ApprovalActor Actor(Guid id, params string[] roles) => new(id, roles.ToHashSet());

    [Fact]
    public void Steps_run_in_order_and_the_last_one_completes_the_approval()
    {
        var a = Approval();
        Assert.Throws<AppException>(() => a.Decide(Actor(Finance, Roles.FinanceOfficer), ApprovalDecisionKind.Approve, null, Documents.Now));
        a.Decide(Actor(Manager, Roles.DepartmentManager), ApprovalDecisionKind.Approve, null, Documents.Now);
        Assert.Equal((ApprovalStatus.Pending, "Budget"), (a.Status, a.CurrentStep!.Name));
        a.Decide(Actor(Finance, Roles.FinanceOfficer), ApprovalDecisionKind.Approve, null, Documents.Now);
        Assert.Equal((ApprovalStatus.Approved, 2), (a.Status, a.Decisions.Count));
    }

    [Fact]
    public void Nobody_approves_their_own_request_whatever_roles_they_hold()
    {
        var a = Approval();
        Assert.Contains("own request", a.DenyReason(Actor(Requester, [.. Roles.All])));
    }

    [Fact]
    public void One_person_cannot_decide_two_steps()
    {
        var a = Approval();
        var both = Actor(Manager, Roles.DepartmentManager, Roles.FinanceOfficer);
        a.Decide(both, ApprovalDecisionKind.Approve, null, Documents.Now);
        Assert.Equal("approval.denied", Assert.Throws<AppException>(() => a.Decide(both, ApprovalDecisionKind.Approve, null, Documents.Now)).Code);
    }

    [Theory]
    [InlineData(ApprovalDecisionKind.Reject, ApprovalStatus.Rejected)]
    [InlineData(ApprovalDecisionKind.Return, ApprovalStatus.Returned)]
    public void Refusing_needs_a_reason_and_ends_the_round(ApprovalDecisionKind kind, ApprovalStatus expected)
    {
        var a = Approval();
        var manager = Actor(Manager, Roles.DepartmentManager);
        Assert.Throws<AppException>(() => a.Decide(manager, kind, " ", Documents.Now));
        a.Decide(manager, kind, "Too expensive.", Documents.Now);
        Assert.Equal(expected, a.Status);
        Assert.All(a.Steps.Skip(1), s => Assert.Equal(ApprovalStepStatus.Cancelled, s.Status));
        Assert.Throws<AppException>(() => a.Decide(manager, ApprovalDecisionKind.Approve, null, Documents.Now));
    }
}
