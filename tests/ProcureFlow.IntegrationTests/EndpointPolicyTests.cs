using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Api.Security;
using ProcureFlow.Application.Common;

namespace ProcureFlow.IntegrationTests;

public sealed class EndpointPolicyTests
{
    // Session routes, plus the demo account list that is mapped only in development.
    private static readonly string[] Anonymous =
        ["POST /api/v1/auth/login", "POST /api/v1/auth/refresh", "POST /api/v1/auth/logout", "GET /api/v1/auth/demo-accounts"];

    // The service decides per document here, and other tests cover those decisions.
    private static readonly string[] CheckedInService =
    [
        "POST /api/v1/auth/change-password", "POST /api/v1/attachments", "DELETE /api/v1/attachments/{id:guid}",
        "POST /api/v1/notifications/{id:guid}/read", "POST /api/v1/notifications/read-all", "POST /api/v1/requisitions/{id:guid}/cancel"
    ];

    [Fact]
    public void Every_write_needs_more_than_permission_to_look()
    {
        var weak = Routes().Where(r => r.Method != "GET" && !Anonymous.Contains(r.Name) && !CheckedInService.Contains(r.Name))
            .Where(r => r.Permissions.Count == 0 || r.Permissions.All(p => p == Permissions.SignedIn || p.EndsWith(".view"))).Select(r => r.Name);
        Assert.Empty(weak);
    }

    [Fact]
    public void Every_api_route_needs_a_permission_unless_listed()
    {
        var open = Routes().Where(r => r.Permissions.Count == 0 && !Anonymous.Contains(r.Name)).Select(r => r.Name);
        Assert.Empty(open);
    }

    private static IReadOnlyList<(string Method, string Name, IReadOnlyList<string> Permissions)> Routes()
    {
        var routes = TestHost.Instance.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Select(e => (Endpoint: e, Path: "/" + e.RoutePattern.RawText!.Trim('/'))).Where(e => e.Path.StartsWith("/api/v1/"))
            .SelectMany(e => e.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Select(m => (Method: m, Name: $"{m} {e.Path}",
                Permissions: (IReadOnlyList<string>)[.. e.Endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
                    .SelectMany(p => p.Requirements).OfType<PermissionRequirement>().Select(r => r.Permission)])) ?? []).ToList();
        Assert.True(routes.Count > 60, $"Only {routes.Count} routes were found.");
        return routes;
    }
}
