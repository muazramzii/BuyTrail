using System.Net;
using System.Net.Http.Headers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.MasterData;
using ProcureFlow.Application.Platform;
using ProcureFlow.Application.Reporting;
using ProcureFlow.Application.Requisitions;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.IntegrationTests;

public sealed class PlatformTests
{
    [Fact]
    public async Task Attachments_follow_the_access_rules_of_their_document()
    {
        var w = await World.CreateAsync();
        var other = await World.CreateAsync();
        var draft = await w.DraftAsync();
        var path = $"/attachments?ownerType=Requisition&ownerId={draft.Id}";
        var saved = await w.Employee.PostAsync<AttachmentDto>(path, File("quote.pdf", "%PDF-1.7 test"u8.ToArray()));

        var download = await w.Employee.SendAsync(HttpMethod.Get, $"/attachments/{saved.Id}/content");
        Assert.Equal("%PDF-1.7 test"u8.ToArray(), await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        foreach (var actor in new[] { other.Employee, other.Manager, w.SupplierUsers[0], w.Receiver })
            await actor.FailGetAsync($"/attachments/{saved.Id}/content", HttpStatusCode.NotFound);
        await other.Employee.FailPostAsync(path, File("x.pdf", "%PDF-1.7"u8.ToArray()), HttpStatusCode.NotFound);

        await w.Employee.FailPostAsync(path, File("tool.exe", [0x4D, 0x5A]), HttpStatusCode.BadRequest);
        await w.Employee.FailPostAsync(path, File("fake.pdf", "<html>"u8.ToArray()), HttpStatusCode.BadRequest);

        await w.Employee.PostAsync<RequisitionDto>($"/requisitions/{draft.Id}/submit", new VersionedRequest(draft.RowVersion));
        await w.Employee.FailPostAsync(path, File("late.pdf", "%PDF-1.7"u8.ToArray()), HttpStatusCode.Forbidden);
        await w.Manager.GetAsync<AttachmentList>(path);

        static MultipartFormDataContent File(string name, byte[] content)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            return new MultipartFormDataContent { { part, "file", name } };
        }
    }

    [Theory]
    [InlineData("UPDATE AuditEvents SET Action = 'changed'")]
    [InlineData("DELETE FROM AuditEvents")]
    [InlineData("UPDATE BudgetLedgerEntries SET ReservedDelta = 0")]
    [InlineData("DELETE FROM BudgetLedgerEntries")]
    public async Task History_tables_refuse_changes_even_from_sql(string sql)
    {
        await World.CreateAsync();
        var error = await Assert.ThrowsAsync<SqlException>(() => TestHost.Instance.DbAsync(db => db.Database.ExecuteSqlRawAsync(sql)));
        Assert.Contains("append-only", error.Message);
    }

    [Fact]
    public async Task Changing_an_audit_event_through_the_context_is_refused()
    {
        var w = await World.CreateAsync();
        await w.DraftAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => TestHost.Instance.DbAsync(async db =>
        {
            db.AuditEvents.Remove(await db.AuditEvents.OrderBy(a => a.Sequence).FirstAsync());
            return await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task Audit_records_who_did_what_without_secrets()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        await w.Manager.DecideAsync(submitted.Id, "return", "Add a second quote.");
        var events = (await w.Auditor.GetAsync<PagedResult<AuditEventDto>>($"/audit-events?entityId={submitted.Id}&sort=occurredAt")).Items;
        Assert.Equal(["requisition.created", "requisition.submitted", "requisition.returned"], events.Select(e => e.Action));
        Assert.Equal("Add a second quote.", events[^1].Reason);
        Assert.All(events, e => Assert.False(string.IsNullOrEmpty(e.CorrelationId)));

        await w.Admin.PostAsync<Application.Identity.UserWithPassword>("/admin/users", new Application.Identity.SaveUserRequest(
            $"audit.{Guid.NewGuid():N}@example.test", "Audited Person", w.Department.Id, null, [Roles.Employee], null, true, null));
        var leaks = await TestHost.Instance.DbAsync(db => db.AuditEvents.CountAsync(a => a.ChangesJson != null
            && (a.ChangesJson.Contains("PasswordHash") || a.ChangesJson.Contains("SecurityStamp") || a.ChangesJson.Contains("TokenHash"))));
        Assert.Equal(0, leaks);
    }

    [Fact]
    public async Task Notifications_reach_the_right_people_once()
    {
        var w = await World.CreateAsync();
        var submitted = await w.SubmittedAsync();
        await DispatchAsync();
        await DispatchAsync();
        var inbox = await w.Manager.GetAsync<NotificationPage>("/notifications");
        var note = Assert.Single(inbox.Items, n => n.Message.Contains(submitted.Reference));
        Assert.Equal(1, inbox.Unread);
        Assert.Empty((await w.Employee.GetAsync<NotificationPage>("/notifications")).Items);
        await w.Alternate.FailPostAsync($"/notifications/{note.Id}/read", new { }, HttpStatusCode.NotFound);
        await w.Manager.SendAsync(HttpMethod.Post, $"/notifications/{note.Id}/read");
        Assert.Equal(0, (await w.Manager.GetAsync<NotificationPage>("/notifications")).Unread);
    }

    [Fact]
    public async Task Redelivering_a_message_does_not_duplicate_the_notification()
    {
        var w = await World.CreateAsync();
        await w.SubmittedAsync();
        await DispatchAsync();
        await TestHost.Instance.DbAsync(db => db.OutboxMessages.Where(m => db.Notifications.Any(n => n.OutboxMessageId == m.Id && n.UserId == w.Manager.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ProcessedAt, (DateTimeOffset?)null)));
        await DispatchAsync();
        Assert.Single((await w.Manager.GetAsync<NotificationPage>("/notifications")).Items);
    }

    [Fact]
    public async Task Dashboard_and_exports_honour_department_scope()
    {
        var w = await World.CreateAsync();
        var other = await World.CreateAsync();
        var order = await w.IssuedOrderAsync();
        await w.ReceiveAsync(order.Id, 10);
        await w.PayAsync(await w.ApprovedInvoiceAsync(order.Id, 10, 2_850m), 8_500m);

        var mine = await w.Manager.GetAsync<DashboardDto>("/dashboard");
        Assert.Equal(20_000m, mine.Kpis.Single(k => k.Key == "committed").Value);
        Assert.Equal(8_500m, mine.Spending!.Sum(s => s.Amount));
        Assert.All(mine.Utilization!, u => Assert.Equal(w.Department.Name, u.Department));
        var theirs = await other.Manager.GetAsync<DashboardDto>($"/dashboard?departmentId={w.Department.Id}");
        Assert.Equal(0m, theirs.Spending!.Sum(s => s.Amount));

        var csv = await (await w.Manager.SendAsync(HttpMethod.Get, "/reports/spending/export")).Content.ReadAsStringAsync();
        Assert.Contains(w.Department.Name, csv);
        Assert.DoesNotContain(w.Department.Name, await (await other.Manager.SendAsync(HttpMethod.Get, "/reports/spending/export")).Content.ReadAsStringAsync());
        foreach (var report in new[] { "supplier-performance", "cycle-time", "commitments" })
        {
            Assert.Equal(HttpStatusCode.OK, (await w.Manager.SendAsync(HttpMethod.Get, $"/reports/{report}")).StatusCode);
            Assert.Equal("text/csv", (await w.Manager.SendAsync(HttpMethod.Get, $"/reports/{report}/export")).Content.Headers.ContentType!.MediaType);
        }
        await w.SupplierUsers[1].GetAsync<DashboardDto>("/dashboard");
        await w.Admin.GetAsync<DashboardDto>("/dashboard");
        await w.Receiver.GetAsync<DashboardDto>("/dashboard");
    }

    [Fact]
    public async Task Thresholds_add_an_approval_step_above_their_amount()
    {
        var w = await World.CreateAsync(budget: 90_000_000m);
        await w.Admin.PostAsync<ThresholdDto>("/admin/approval-thresholds", new SaveThresholdRequest(ApprovalDocumentType.Requisition, 50_000_000m, Roles.FinanceManager, "Executive approval", true, null));
        var submitted = await w.SubmittedAsync(quantity: 1, price: 60_000_000m);
        Assert.Equal(["Department approval", "Budget review", "Executive approval"], submitted.Approvals.Single().Steps.Select(s => s.Name));
        await w.Manager.DecideAsync(submitted.Id, "approve");
        await w.FinanceOfficer.DecideAsync(submitted.Id, "approve");
        await w.AssertBudgetAsync(available: 90_000_000m);
        await w.FinanceManager.DecideAsync(submitted.Id, "approve");
        await w.AssertBudgetAsync(available: 30_000_000m, reserved: 60_000_000m);
    }

    [Fact]
    public async Task Hub_and_health_answer()
    {
        var http = TestHost.Instance.Client();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync("/hubs/notifications/negotiate?negotiateVersion=1", null)).StatusCode);
        var missing = await http.GetAsync("/api/v1/nope");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private static async Task DispatchAsync()
    {
        while (await TestHost.Instance.InScopeAsync(s => s.GetRequiredService<OutboxDispatcher>().DispatchAsync(default)) > 0) { }
    }
}
