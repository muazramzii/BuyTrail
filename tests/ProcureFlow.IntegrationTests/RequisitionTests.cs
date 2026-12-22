using System.Net;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Requisitions;
using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Requisitions;

namespace ProcureFlow.IntegrationTests;

public sealed class RequisitionTests
{
    [Fact]
    public async Task Approval_moves_through_manager_and_finance_and_reserves_the_budget()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync(quantity: 3, price: 333.335m, tax: 6);
        Assert.Equal(RequisitionStatus.PendingManager, submitted.Status);
        Assert.Equal((1_000.01m, 60.00m, 1_060.01m), (submitted.Subtotal, submitted.TaxTotal, submitted.Total));

        await w.Manager.DecideAsync(submitted.Id, "approve");
        Assert.Equal(RequisitionStatus.PendingFinance, (await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}")).Status);
        await w.AssertBudgetAsync(available: 100_000m);

        await w.FinanceOfficer.DecideAsync(submitted.Id, "approve");
        var approved = await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}");
        Assert.Equal((RequisitionStatus.Approved, 1_060.01m), (approved.Status, approved.ReservedAmount));
        await w.AssertBudgetAsync(available: 98_939.99m, reserved: 1_060.01m);
    }

    [Fact]
    public async Task Return_lets_the_requester_revise_and_keeps_each_submitted_version()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        var approval = await w.Manager.PendingAsync(submitted.Id);
        var missing = await w.Manager.FailPostAsync($"/approvals/{approval.Id}/return", new DecisionRequest(approval.RowVersion, " "), HttpStatusCode.BadRequest);
        Assert.Contains("reason", missing.Errors!.Keys);

        await w.Manager.DecideAsync(submitted.Id, "return", "Please reduce the quantity.");
        var returned = await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}");
        Assert.Equal((RequisitionStatus.RevisionRequired, "Please reduce the quantity."), (returned.Status, returned.StatusReason));

        var revised = await w.Employee.PutAsync<RequisitionDto>($"/requisitions/{returned.Id}", w.Request(quantity: 8, version: returned.RowVersion));
        var again = await w.Employee.PostAsync<RequisitionDto>($"/requisitions/{revised.Id}/submit", new VersionedRequest(revised.RowVersion));
        Assert.Equal(RequisitionStatus.PendingManager, again.Status);
        Assert.Equal([30_000m, 24_000m], again.Snapshots.OrderBy(s => s.RevisionNo).Select(s => s.Total));
        Assert.Equal(2, again.Approvals.Count);
    }

    [Fact]
    public async Task Rejection_is_final()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        await w.Manager.DecideAsync(submitted.Id, "reject", "Not needed this year.");
        var rejected = await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}");
        Assert.Equal(RequisitionStatus.Rejected, rejected.Status);
        var edit = await w.Employee.FailPutAsync($"/requisitions/{rejected.Id}", w.Request(version: rejected.RowVersion), HttpStatusCode.Conflict);
        Assert.Equal("invalid_transition", edit.Code);
        Assert.Equal("invalid_transition",
            (await w.Employee.FailPostAsync($"/requisitions/{rejected.Id}/submit", new VersionedRequest(rejected.RowVersion), HttpStatusCode.Conflict)).Code);
    }

    [Fact]
    public async Task A_manager_never_approves_their_own_request()
    {
        var w = await World.CreateAsync();
        var draft = await w.Manager.PostAsync<RequisitionDto>("/requisitions", w.Request());
        var submitted = await w.Manager.PostAsync<RequisitionDto>($"/requisitions/{draft.Id}/submit", new VersionedRequest(draft.RowVersion));
        var approval = await w.Alternate.PendingAsync(submitted.Id);
        var response = await w.Manager.SendAsync(HttpMethod.Post, $"/approvals/{approval.Id}/approve", new DecisionRequest(approval.RowVersion, null));
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        await w.Alternate.DecideAsync(submitted.Id, "approve");
        Assert.Equal(RequisitionStatus.PendingFinance, (await w.Manager.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}")).Status);
    }

    [Fact]
    public async Task The_wrong_approver_cannot_decide_and_finance_cannot_skip_the_manager()
    {
        var w = await World.CreateAsync();
        var other = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        var approval = await w.Manager.PendingAsync(submitted.Id);
        foreach (var actor in new[] { other.Manager, w.Alternate, w.FinanceOfficer })
        {
            var response = await actor.SendAsync(HttpMethod.Post, $"/approvals/{approval.Id}/approve", new DecisionRequest(approval.RowVersion, null));
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        }
        await w.Admin.FailPostAsync($"/approvals/{approval.Id}/approve", new DecisionRequest(approval.RowVersion, null), HttpStatusCode.Forbidden);
        Assert.Equal(RequisitionStatus.PendingManager, (await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}")).Status);
    }

    [Fact]
    public async Task Requests_stay_inside_their_department()
    {
        var w = await World.CreateAsync();
        var other = await World.CreateAsync();
        var draft = await w.DraftAsync();
        await other.Employee.FailGetAsync($"/requisitions/{draft.Id}", HttpStatusCode.NotFound);
        await other.Manager.FailGetAsync($"/requisitions/{draft.Id}", HttpStatusCode.NotFound);
        await other.Employee.FailPutAsync($"/requisitions/{draft.Id}", other.Request(version: draft.RowVersion), HttpStatusCode.NotFound);
        Assert.Empty((await other.Employee.GetAsync<PagedResult<RequisitionListItem>>("/requisitions")).Items);
        var foreign = await other.Employee.FailPostAsync("/requisitions", w.Request(), HttpStatusCode.BadRequest);
        Assert.Contains("departmentId", foreign.Errors!.Keys);
    }

    [Fact]
    public async Task A_stale_version_is_refused_with_409()
    {
        var w = await World.CreateAsync();
        var draft = await w.DraftAsync();
        await w.Employee.PutAsync<RequisitionDto>($"/requisitions/{draft.Id}", w.Request(quantity: 5, version: draft.RowVersion));
        var stale = await w.Employee.FailPutAsync($"/requisitions/{draft.Id}", w.Request(quantity: 6, version: draft.RowVersion), HttpStatusCode.Conflict);
        Assert.Equal("stale_version", stale.Code);
        await w.Employee.FailPutAsync($"/requisitions/{draft.Id}", w.Request(quantity: 6), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Bad_input_returns_field_errors()
    {
        var w = await World.CreateAsync();
        var problem = await w.Employee.FailPostAsync("/requisitions",
            new SaveRequisitionRequest("", w.Department.Id, w.CostCentre.Id, w.Category.Id, World.Today.AddDays(5), "", [], null), HttpStatusCode.BadRequest);
        Assert.Contains("title", problem.Errors!.Keys);
        Assert.Contains("justification", problem.Errors.Keys);
        var draft = await w.Employee.SendAsync(HttpMethod.Post, "/requisitions", w.Request(quantity: -1));
        Assert.Equal(HttpStatusCode.BadRequest, draft.StatusCode);
    }

    [Fact]
    public async Task Submitting_twice_with_one_key_returns_the_first_result_and_a_changed_payload_conflicts()
    {
        var w = await World.CreateAsync();
        var draft = await w.DraftAsync();
        var key = Guid.NewGuid().ToString();
        var request = new VersionedRequest(draft.RowVersion);
        var first = await w.Employee.PostAsync<RequisitionDto>($"/requisitions/{draft.Id}/submit", request, key);
        var retry = await w.Employee.PostAsync<RequisitionDto>($"/requisitions/{draft.Id}/submit", request, key);
        Assert.Equal((first.Id, first.Reference, first.SubmittedAt), (retry.Id, retry.Reference, retry.SubmittedAt));
        Assert.Equal(1, await TestHost.Instance.DbAsync(db => db.ApprovalInstances.CountAsync(a => a.DocumentId == draft.Id)));

        var altered = await w.Employee.FailPostAsync($"/requisitions/{draft.Id}/submit", new VersionedRequest(first.RowVersion), HttpStatusCode.Conflict, key);
        Assert.Equal("idempotency.key_reused", altered.Code);
    }

    [Fact]
    public async Task Concurrent_identical_submits_create_one_approval()
    {
        var w = await World.CreateAsync();
        var draft = await w.DraftAsync();
        var key = Guid.NewGuid().ToString();
        var results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => w.Employee.PostAsync<RequisitionDto>($"/requisitions/{draft.Id}/submit", new VersionedRequest(draft.RowVersion), key)));
        Assert.Single(results.Select(r => r.SubmittedAt).Distinct());
        Assert.Equal(1, await TestHost.Instance.DbAsync(db => db.ApprovalInstances.CountAsync(a => a.DocumentId == draft.Id)));
    }

    [Fact]
    public async Task Finance_cannot_approve_more_than_is_available()
    {
        var w = await World.CreateAsync(budget: 20_000m);
        var submitted = await w.SubmittedAsync();
        await w.Manager.DecideAsync(submitted.Id, "approve");
        var approval = await w.FinanceOfficer.PendingAsync(submitted.Id);
        Assert.False(approval.Budget!.IsSufficient);
        var problem = await w.FinanceOfficer.FailPostAsync($"/approvals/{approval.Id}/approve", new DecisionRequest(approval.RowVersion, null), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("budget.insufficient", problem.Code);
        await w.AssertBudgetAsync(available: 20_000m);
        Assert.Equal(RequisitionStatus.PendingFinance, (await w.Employee.GetAsync<RequisitionDto>($"/requisitions/{submitted.Id}")).Status);
    }

    [Fact]
    public async Task Simultaneous_reservations_cannot_overspend_the_budget()
    {
        var w = await World.CreateAsync(budget: 100_000m);
        var approvals = new List<ApprovalDetail>();
        for (var i = 0; i < 6; i++)
        {
            var submitted = await w.SubmittedAsync();
            await w.Manager.DecideAsync(submitted.Id, "approve");
            approvals.Add(await w.FinanceOfficer.PendingAsync(submitted.Id));
        }
        var responses = await Task.WhenAll(approvals.Select(a =>
            w.FinanceOfficer.SendAsync(HttpMethod.Post, $"/approvals/{a.Id}/approve", new DecisionRequest(a.RowVersion, null))));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        await w.AssertBudgetAsync(available: 10_000m, reserved: 90_000m);
        var entries = await TestHost.Instance.DbAsync(db => db.BudgetLedgerEntries.CountAsync(e => e.BudgetAllocationId == w.BudgetId && e.Type == BudgetLedgerType.Reserved));
        Assert.Equal(3, entries);
    }

    [Fact]
    public async Task Cancelling_an_approved_request_releases_the_reservation_only_for_authorised_roles()
    {
        var w = await World.CreateAsync();
        var approved = await w.ApprovedAsync();
        await w.Employee.FailPostAsync($"/requisitions/{approved.Id}/cancel", new ReasonRequest(approved.RowVersion, "Changed my mind."), HttpStatusCode.Forbidden);
        await w.FinanceOfficer.PostAsync<RequisitionDto>($"/requisitions/{approved.Id}/cancel", new ReasonRequest(approved.RowVersion, "Project was postponed."));
        await w.AssertBudgetAsync(available: 100_000m);
    }

    [Fact]
    public async Task A_requester_can_withdraw_before_approval()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        var cancelled = await w.Employee.PostAsync<RequisitionDto>($"/requisitions/{submitted.Id}/cancel", new ReasonRequest(submitted.RowVersion, "No longer needed."));
        Assert.Equal(RequisitionStatus.Cancelled, cancelled.Status);
        Assert.Empty((await w.Manager.GetAsync<PagedResult<ApprovalListItem>>("/approvals/inbox")).Items);
    }

    [Fact]
    public async Task Lists_page_search_sort_and_filter()
    {
        var w = await World.CreateAsync();
        foreach (var (title, price) in new[] { ("Alpha chairs", 100m), ("Beta desks", 300m), ("Gamma chairs", 200m) })
            await w.Employee.PostAsync<RequisitionDto>("/requisitions", w.Request(quantity: 1, price: price, title: title));
        var chairs = await w.Employee.GetAsync<PagedResult<RequisitionListItem>>("/requisitions?search=chairs&sort=-total");
        Assert.Equal(["Gamma chairs", "Alpha chairs"], chairs.Items.Select(i => i.Title));
        var second = await w.Employee.GetAsync<PagedResult<RequisitionListItem>>("/requisitions?page=2&pageSize=2&sort=title");
        Assert.Equal((3, 1), (second.Total, second.Items.Count));
        Assert.Equal(0, (await w.Employee.GetAsync<PagedResult<RequisitionListItem>>("/requisitions?status=Approved")).Total);
    }
}
