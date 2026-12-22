using Microsoft.AspNetCore.Authorization;
using ProcureFlow.Application.Common;
using ProcureFlow.Infrastructure.Identity;

namespace ProcureFlow.Api.Security;

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>Checks the permission against roles loaded from the database for this request, not claims in the token.</summary>
public sealed class PermissionHandler(CurrentUser user) : AuthorizationHandler<PermissionRequirement>
{
    public const string PasswordChangeRequired = "password-change-required";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (user.IsSystem) return Task.CompletedTask;
        if (user.MustChangePassword && requirement.Permission != Permissions.SignedIn)
            context.Fail(new AuthorizationFailureReason(this, PasswordChangeRequired));
        else if (user.Permissions.Contains(requirement.Permission)) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class PermissionExtensions
{
    /// <summary>Declares who may call the endpoint. Endpoints without this are denied by the fallback policy.</summary>
    public static T Requires<T>(this T builder, string permission) where T : IEndpointConventionBuilder =>
        builder.RequireAuthorization(p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)));
}
