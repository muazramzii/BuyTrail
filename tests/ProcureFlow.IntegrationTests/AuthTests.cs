using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.IntegrationTests;

public sealed partial class AuthTests
{
    private const string Password = "Correct-Horse-42";

    [Fact]
    public async Task Login_sets_protected_cookies_and_identifies_the_caller()
    {
        var w = await World.CreateAsync();
        await SetPasswordAsync(w.Employee.Id);
        using var http = TestHost.Instance.Client();
        var response = await LoginAsync(http, w.Employee.User!.Email!, Password);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        foreach (var name in new[] { "pf_at", "pf_rt" })
        {
            var cookie = cookies.Single(c => c.StartsWith(name + "="));
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        }
        var jar = Jar(response);
        var me = await SendAsync(http, HttpMethod.Get, "/api/v1/auth/me", jar);
        Assert.Contains(w.Employee.User.Email!, await me.Content.ReadAsStringAsync());

        async Task<IEnumerable<string>> Actions(string query) =>
            (await w.Auditor.GetAsync<PagedResult<Application.Platform.AuditEventDto>>($"/audit-events?entityId={w.Employee.Id}{query}")).Items.Select(e => e.Action);
        Assert.Contains("auth.login", await Actions(""));
        Assert.DoesNotContain("auth.login", await Actions("&signIns=false"));
    }

    [Fact]
    public async Task Parallel_sign_ins_all_work_and_parallel_guesses_still_lock_the_account()
    {
        var w = await World.CreateAsync();
        await SetPasswordAsync(w.Employee.Id);
        using var http = TestHost.Instance.Client();
        var mixed = await Task.WhenAll(new[] { Password, "wrong-1", Password, "wrong-2", Password }.Select(p => LoginAsync(http, w.Employee.User!.Email!, p)));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Unauthorized, HttpStatusCode.NoContent, HttpStatusCode.Unauthorized, HttpStatusCode.NoContent],
            mixed.Select(r => r.StatusCode));

        await Task.WhenAll(Enumerable.Range(0, 7).Select(i => LoginAsync(http, w.Employee.User!.Email!, $"guess-{i}")));
        var locked = await (await LoginAsync(http, w.Employee.User!.Email!, Password)).Content.ReadFromJsonAsync<Problem>();
        Assert.Equal("auth.locked", locked!.Code);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_look_the_same_and_repeated_failures_lock_the_account()
    {
        var w = await World.CreateAsync();
        await SetPasswordAsync(w.Employee.Id);
        using var http = TestHost.Instance.Client();
        var unknown = await (await LoginAsync(http, "nobody@example.test", Password)).Content.ReadFromJsonAsync<Problem>();
        for (var i = 0; i < 5; i++)
        {
            var wrong = await LoginAsync(http, w.Employee.User!.Email!, "wrong-password");
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            var problem = await wrong.Content.ReadFromJsonAsync<Problem>();
            Assert.Equal((unknown!.Code, unknown.Detail), (problem!.Code, problem.Detail));
        }
        var locked = await (await LoginAsync(http, w.Employee.User!.Email!, Password)).Content.ReadFromJsonAsync<Problem>();
        Assert.Equal("auth.locked", locked!.Code);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_late_reuse_ends_the_session()
    {
        var w = await World.CreateAsync();
        await SetPasswordAsync(w.Employee.Id);
        using var http = TestHost.Instance.Client();
        var first = Jar(await LoginAsync(http, w.Employee.User!.Email!, Password));
        var refreshed = await SendAsync(http, HttpMethod.Post, "/api/v1/auth/refresh", first);
        Assert.Equal(HttpStatusCode.NoContent, refreshed.StatusCode);
        var second = Jar(refreshed);
        Assert.NotEqual(first["pf_rt"], second["pf_rt"]);

        // Age the first use past the window that tolerates two tabs refreshing at once.
        await TestHost.Instance.DbAsync(db => db.RefreshTokens.Where(t => t.UsedAt != null && t.Session!.UserId == w.Employee.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTimeOffset.UtcNow.AddMinutes(-5))));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(http, HttpMethod.Post, "/api/v1/auth/refresh", first)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(http, HttpMethod.Get, "/api/v1/auth/me", second)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(http, HttpMethod.Post, "/api/v1/auth/refresh", second)).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_access_token_immediately()
    {
        var w = await World.CreateAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await w.Employee.SendAsync(HttpMethod.Post, "/auth/logout")).StatusCode);
        await w.Employee.FailGetAsync("/auth/me", HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Changes_without_the_csrf_header_or_from_another_origin_are_refused()
    {
        var w = await World.CreateAsync();
        await SetPasswordAsync(w.Employee.Id);
        using var http = TestHost.Instance.Client();
        var jar = Jar(await LoginAsync(http, w.Employee.User!.Email!, Password));
        var body = w.Request();

        using var missing = Request(HttpMethod.Post, "/api/v1/requisitions", jar, csrf: false);
        missing.Content = JsonContent.Create(body);
        Assert.Contains("csrf.rejected", await (await http.SendAsync(missing)).Content.ReadAsStringAsync());

        using var foreign = Request(HttpMethod.Post, "/api/v1/requisitions", jar);
        foreign.Headers.Add("Origin", "https://evil.example");
        foreign.Content = JsonContent.Create(body);
        Assert.Contains("csrf.rejected", await (await http.SendAsync(foreign)).Content.ReadAsStringAsync());

        using var own = Request(HttpMethod.Post, "/api/v1/requisitions", jar);
        own.Headers.Add("Origin", "https://localhost");
        own.Content = JsonContent.Create(body);
        Assert.Equal(HttpStatusCode.Created, (await http.SendAsync(own)).StatusCode);
    }

    [Fact]
    public async Task A_temporary_password_must_be_changed_before_anything_else()
    {
        var w = await World.CreateAsync();
        var created = await w.Admin.PostAsync<UserWithPassword>("/admin/users", new SaveUserRequest($"new.{Guid.NewGuid():N}@example.test", "New Starter",
            w.Department.Id, null, [Roles.Employee], null, true, null));
        using var http = TestHost.Instance.Client();
        var jar = Jar(await LoginAsync(http, created.User.Email, created.TemporaryPassword));
        Assert.Contains("auth.password_change_required", await (await SendAsync(http, HttpMethod.Get, "/api/v1/requisitions", jar)).Content.ReadAsStringAsync());

        using var change = Request(HttpMethod.Post, "/api/v1/auth/change-password", jar);
        change.Content = JsonContent.Create(new ChangePasswordRequest(created.TemporaryPassword, Password));
        Assert.Equal(HttpStatusCode.NoContent, (await http.SendAsync(change)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(http, HttpMethod.Get, "/api/v1/requisitions", jar)).StatusCode);
    }

    [Fact]
    public async Task Deactivating_a_user_ends_their_access_at_once()
    {
        var w = await World.CreateAsync();
        var user = await w.Admin.GetAsync<UserDto>($"/admin/users/{w.Employee.Id}");
        await w.Admin.PutAsync<UserDto>($"/admin/users/{user.Id}", new SaveUserRequest(user.Email, user.DisplayName, user.DepartmentId, null, user.Roles, null, false, user.ConcurrencyStamp));
        await w.Employee.FailGetAsync("/auth/me", HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void Every_endpoint_declares_a_permission_or_is_deliberately_public()
    {
        string[] open = ["/api/v1/auth/login", "/api/v1/auth/refresh", "/api/v1/auth/logout", "/health", "/api/{**path}"];
        var endpoints = TestHost.Instance.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.True(endpoints.Count > 90, $"Only {endpoints.Count} endpoints were found.");
        foreach (var endpoint in endpoints)
        {
            var route = "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) Assert.Contains(route, open);
            else Assert.True(endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().Any(p => p.Requirements.OfType<Api.Security.PermissionRequirement>().Any()),
                $"{route} does not declare a permission.");
        }
    }

    [Theory]
    [MemberData(nameof(ProtectedPaths))]
    public async Task Anonymous_callers_get_401(string path) => await Actor.Anonymous().FailGetAsync(path, HttpStatusCode.Unauthorized);

    public static TheoryData<string> ProtectedPaths => ["/requisitions", "/approvals/inbox", "/budgets", "/suppliers", "/rfqs", "/purchase-orders", "/goods-receipts",
        "/invoices", "/payments", "/dashboard", "/reports/spending", "/notifications", "/audit-events", "/admin/users", "/lookups"];

    [Fact]
    public async Task Roles_reach_only_their_own_areas()
    {
        var w = await World.CreateAsync();
        (Actor Actor, string[] Denied)[] rules =
        [
            (w.Employee, ["/approvals/inbox", "/budgets", "/suppliers", "/rfqs", "/purchase-orders", "/goods-receipts", "/invoices", "/payments", "/reports/spending", "/audit-events", "/admin/users"]),
            (w.Manager, ["/invoices", "/payments", "/suppliers", "/audit-events", "/admin/users"]),
            (w.FinanceOfficer, ["/audit-events", "/admin/users", "/portal/invitations"]),
            (w.Procurement, ["/approvals/inbox", "/budgets", "/payments", "/audit-events", "/admin/users"]),
            (w.Receiver, ["/requisitions", "/budgets", "/rfqs", "/invoices", "/payments", "/reports/spending"]),
            (w.SupplierUsers[0], ["/requisitions", "/budgets", "/suppliers", "/rfqs", "/goods-receipts", "/reports/spending", "/lookups", "/audit-events"]),
            (w.Auditor, ["/approvals/inbox", "/admin/users", "/portal/invitations"]),
            (w.Admin, ["/approvals/inbox", "/requisitions", "/rfqs", "/purchase-orders", "/invoices", "/payments", "/audit-events"])
        ];
        foreach (var (actor, denied) in rules)
            foreach (var path in denied) await actor.FailGetAsync(path, HttpStatusCode.Forbidden);
        Assert.NotEmpty((await w.Auditor.GetAsync<PagedResult<Application.Platform.AuditEventDto>>("/audit-events")).Items);
    }

    private static Task SetPasswordAsync(Guid userId) => TestHost.Instance.InScopeAsync(async s =>
    {
        var users = s.GetRequiredService<UserManager<AppUser>>();
        var result = await users.AddPasswordAsync((await users.FindByIdAsync(userId.ToString()))!, Password);
        Assert.True(result.Succeeded);
        return 0;
    });

    private static Task<HttpResponseMessage> LoginAsync(HttpClient http, string email, string password) =>
        http.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));

    private static Dictionary<string, string> Jar(HttpResponseMessage response) => response.Headers.GetValues("Set-Cookie")
        .Select(c => CookiePair().Match(c)).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string path, Dictionary<string, string> jar)
    {
        using var request = Request(method, path, jar);
        return await http.SendAsync(request);
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, Dictionary<string, string> jar, bool csrf = true)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", string.Join("; ", jar.Select(c => $"{c.Key}={c.Value}")));
        if (csrf) request.Headers.Add("X-CSRF-Token", Uri.UnescapeDataString(jar["pf_csrf"]));
        return request;
    }

    [GeneratedRegex("^([^=]+)=([^;]*)")]
    private static partial Regex CookiePair();
}
