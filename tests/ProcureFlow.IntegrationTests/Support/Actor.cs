using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Api.Security;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Platform;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.IntegrationTests.Support;

public sealed record Problem(int Status, string Code, string Detail, Dictionary<string, string[]>? Errors);

/// <summary>A signed-in person calling the API over HTTP with real cookies and CSRF headers.</summary>
public sealed class Actor
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _http = TestHost.Instance.Client();

    private Actor(AppUser? user) => User = user;

    public AppUser? User { get; }
    public Guid Id => User!.Id;
    public Guid SessionId { get; private set; }

    public static Actor Anonymous() => new(null);

    /// <summary>Opens a session directly, skipping the slow password hash. Login itself is covered by its own tests.</summary>
    public static async Task<Actor> SignInAsync(AppUser user)
    {
        var actor = new Actor(user);
        await TestHost.Instance.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var now = DateTimeOffset.UtcNow;
            var session = new UserSession(user.Id, "tests", now, now.AddHours(1));
            db.UserSessions.Add(session);
            await db.SaveChangesAsync();
            var (token, _) = services.GetRequiredService<IAccessTokenIssuer>().Issue(user, session.Id);
            actor.SessionId = session.Id;
            actor._http.DefaultRequestHeaders.Add("Cookie", $"{AuthCookies.Access}={token}");
            actor._http.DefaultRequestHeaders.Add(AuthCookies.CsrfHeader, services.GetRequiredService<AuthCookies>().CsrfTokenFor(session.Id));
            return 0;
        });
        return actor;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        if (body is HttpContent content) request.Content = content;
        else if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        // Most callers do not care about the key, so each call gets a fresh one unless a test sets it.
        if (method == HttpMethod.Post) request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await _http.SendAsync(request);
    }

    public Task<T> GetAsync<T>(string path) => ReadAsync<T>(HttpMethod.Get, path, null, null);
    public Task<T> PostAsync<T>(string path, object body, string? key = null) => ReadAsync<T>(HttpMethod.Post, path, body, key);
    public Task<T> PutAsync<T>(string path, object body) => ReadAsync<T>(HttpMethod.Put, path, body, null);

    public Task<Problem> FailGetAsync(string path, HttpStatusCode expected) => FailAsync(HttpMethod.Get, path, null, expected, null);
    public Task<Problem> FailPostAsync(string path, object body, HttpStatusCode expected, string? key = null) => FailAsync(HttpMethod.Post, path, body, expected, key);
    public Task<Problem> FailPutAsync(string path, object body, HttpStatusCode expected) => FailAsync(HttpMethod.Put, path, body, expected, null);

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, object? body, string? key)
    {
        using var response = await SendAsync(method, path, body, key);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path} returned {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private async Task<Problem> FailAsync(HttpMethod method, string path, object? body, HttpStatusCode expected, string? key)
    {
        using var response = await SendAsync(method, path, body, key);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {path} returned {(int)response.StatusCode}, expected {(int)expected}: {text}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonSerializer.Deserialize<Problem>(text, Json)!;
    }
}
