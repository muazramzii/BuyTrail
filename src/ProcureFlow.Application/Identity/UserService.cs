using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using DomainRoles = ProcureFlow.Domain.Security.Roles;

namespace ProcureFlow.Application.Identity;

public sealed record UserDto(
    Guid Id, string Email, string DisplayName, Guid? DepartmentId, string? DepartmentName, Guid? SupplierId, string? SupplierName,
    IReadOnlyList<string> Roles, IReadOnlyList<Guid> ReceivingDepartmentIds, bool IsActive, bool MustChangePassword,
    DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt, string ConcurrencyStamp);

public sealed record SaveUserRequest(
    string? Email, string? DisplayName, Guid? DepartmentId, Guid? SupplierId, IReadOnlyList<string>? Roles,
    IReadOnlyList<Guid>? ReceivingDepartmentIds, bool IsActive, string? ConcurrencyStamp);

/// <summary>The temporary password is returned once and never stored in clear text.</summary>
public sealed record UserWithPassword(UserDto User, string TemporaryPassword);

public sealed class UserService(UseCase uc, UserManager<AppUser> users, AuthService auth)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<UserDto>> ListAsync(ListQuery list, string? role, CancellationToken ct)
    {
        var query = Db.Users.AsNoTracking();
        if (list.Term is { } term) query = query.Where(u => u.DisplayName.Contains(term) || u.Email!.Contains(term));
        if (list.DepartmentId is { } department) query = query.Where(u => u.DepartmentId == department);
        if (list.Status is "Active" or "Inactive") query = query.Where(u => u.IsActive == (list.Status == "Active"));
        if (!string.IsNullOrEmpty(role))
            query = query.Where(u => Db.UserRoles.Any(ur => ur.UserId == u.Id && Db.Roles.Any(r => r.Id == ur.RoleId && r.Name == role)));
        return await Project(query.SortBy(list.Sort, "name", new()
        {
            ["name"] = u => u.DisplayName,
            ["email"] = u => u.Email,
            ["lastLoginAt"] = u => u.LastLoginAt
        })).ToPageAsync(list, ct);
    }

    public async Task<UserDto> GetAsync(Guid id, CancellationToken ct) =>
        await Project(Db.Users.AsNoTracking().Where(u => u.Id == id)).FirstOrDefaultAsync(ct) ?? throw Fail.NotFound("User");

    public Task<UserWithPassword> CreateAsync(SaveUserRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        await CheckAsync(request, null, ct);
        var password = TemporaryPassword();
        var user = new AppUser { MustChangePassword = true, CreatedAt = uc.Now };
        Apply(user, request);
        Require(await users.CreateAsync(user, password));
        Require(await users.AddToRolesAsync(user, request.Roles!));
        await LinkAsync(user.Id, request, ct);
        uc.Audit.Event("user.created", "User", user.Id, user.Email!, $"Roles: {string.Join(", ", request.Roles!)}");
        await Db.SaveChangesAsync(ct);
        return new UserWithPassword(await GetAsync(user.Id, ct), password);
    }, ct);

    public Task<UserDto> UpdateAsync(Guid id, SaveUserRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var user = await Db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw Fail.NotFound("User");
        if (user.ConcurrencyStamp != request.ConcurrencyStamp) throw Fail.Stale();
        await CheckAsync(request, id, ct);
        if (id == uc.User.UserId && (!request.IsActive || !request.Roles!.Contains(DomainRoles.Admin)))
            throw Fail.Rule("user.self_lockout", "You cannot remove your own administrator access.");
        var before = await users.GetRolesAsync(user);
        Apply(user, request);
        uc.Audit.Record("user.updated", user, user.Email!);
        Require(await users.UpdateAsync(user));
        var removed = before.Except(request.Roles!).ToList();
        var added = request.Roles!.Except(before).ToList();
        if (removed.Count > 0) Require(await users.RemoveFromRolesAsync(user, removed));
        if (added.Count > 0) Require(await users.AddToRolesAsync(user, added));
        if (removed.Count + added.Count > 0)
            uc.Audit.Event("user.roles_changed", "User", id, user.Email!, $"Added: {Text(added)}. Removed: {Text(removed)}.");
        await LinkAsync(id, request, ct);
        if (!request.IsActive) await auth.RevokeSessionsAsync(id, "Account deactivated", null, ct);
        await Db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }, ct);

    public Task<UserWithPassword> ResetPasswordAsync(Guid id, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var user = await Db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw Fail.NotFound("User");
        var password = TemporaryPassword();
        Require(await users.RemovePasswordAsync(user));
        Require(await users.AddPasswordAsync(user, password));
        user.MustChangePassword = true;
        user.LockoutEnd = null;
        await auth.RevokeSessionsAsync(id, "Password reset", null, ct);
        uc.Audit.Event("user.password_reset", "User", id, user.Email!);
        await Db.SaveChangesAsync(ct);
        return new UserWithPassword(await GetAsync(id, ct), password);
    }, ct);

    private async Task CheckAsync(SaveUserRequest r, Guid? id, CancellationToken ct)
    {
        var roles = r.Roles ?? [];
        var supplier = roles.Contains(DomainRoles.Supplier);
        var normalized = users.NormalizeEmail(r.Email?.Trim());
        var receiving = (r.ReceivingDepartmentIds ?? []).Distinct().ToList();
        new Validator()
            .Text(r.Email, "email", "Email", 256).Check(r.Email?.Contains('@') ?? false, "email", "Enter a valid email address.")
            .Check(!await Db.Users.AnyAsync(u => u.NormalizedEmail == normalized && u.Id != id, ct), "email", "Another account uses this email.")
            .Text(r.DisplayName, "displayName", "Name", 150)
            .Check(roles.Count > 0, "roles", "Choose at least one role.")
            .Check(roles.All(DomainRoles.All.Contains), "roles", "One of the roles does not exist.")
            .Check(!supplier || roles.Count == 1, "roles", "Supplier accounts cannot hold internal roles.")
            .Check(!supplier || await Db.Suppliers.AnyAsync(s => s.Id == r.SupplierId, ct), "supplierId", "Choose the supplier this account belongs to.")
            .Check(supplier || await Db.Departments.AnyAsync(d => d.Id == r.DepartmentId, ct), "departmentId", "Choose a department.")
            .Check(!roles.Contains(DomainRoles.ReceivingOfficer) || receiving.Count > 0, "receivingDepartmentIds", "Assign at least one department to receive for.")
            .Check(await Db.Departments.CountAsync(d => receiving.Contains(d.Id), ct) == receiving.Count, "receivingDepartmentIds", "One of the departments does not exist.")
            .ThrowIfInvalid();
    }

    private static void Apply(AppUser user, SaveUserRequest r)
    {
        var supplier = r.Roles!.Contains(DomainRoles.Supplier);
        user.Email = user.UserName = r.Email!.Trim();
        user.DisplayName = r.DisplayName!.Trim();
        user.DepartmentId = supplier ? null : r.DepartmentId;
        user.IsActive = r.IsActive;
    }

    private async Task LinkAsync(Guid userId, SaveUserRequest r, CancellationToken ct)
    {
        var supplierId = r.Roles!.Contains(DomainRoles.Supplier) ? r.SupplierId : null;
        var link = await Db.SupplierUsers.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (link is not null && link.SupplierId != supplierId) Db.SupplierUsers.Remove(link);
        if (supplierId is { } id && link?.SupplierId != id) Db.SupplierUsers.Add(new SupplierUser { UserId = userId, SupplierId = id });

        var wanted = r.Roles!.Contains(DomainRoles.ReceivingOfficer) ? (r.ReceivingDepartmentIds ?? []).ToHashSet() : [];
        var existing = await Db.ReceivingAssignments.Where(a => a.UserId == userId).ToListAsync(ct);
        Db.ReceivingAssignments.RemoveRange(existing.Where(a => !wanted.Contains(a.DepartmentId)));
        Db.ReceivingAssignments.AddRange(wanted.Where(d => existing.All(a => a.DepartmentId != d))
            .Select(d => new ReceivingAssignment { UserId = userId, DepartmentId = d }));
    }

    private IQueryable<UserDto> Project(IQueryable<AppUser> query) => query.Select(u => new UserDto(u.Id, u.Email!, u.DisplayName, u.DepartmentId,
        Db.Departments.Where(d => d.Id == u.DepartmentId).Select(d => d.Name).FirstOrDefault(),
        Db.SupplierUsers.Where(s => s.UserId == u.Id).Select(s => (Guid?)s.SupplierId).FirstOrDefault(),
        Db.SupplierUsers.Where(s => s.UserId == u.Id).Select(s => s.Supplier!.Name).FirstOrDefault(),
        Db.UserRoles.Where(ur => ur.UserId == u.Id).Join(Db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!).OrderBy(n => n).ToList(),
        Db.ReceivingAssignments.Where(a => a.UserId == u.Id).Select(a => a.DepartmentId).ToList(),
        u.IsActive, u.MustChangePassword, u.CreatedAt, u.LastLoginAt, u.ConcurrencyStamp!));

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw Fail.Validation("email", string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    private static string Text(List<string> roles) => roles.Count == 0 ? "none" : string.Join(", ", roles);

    /// <summary>Random, and always satisfies the password policy.</summary>
    public static string TemporaryPassword() =>
        $"{RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ", 3)}{RandomNumberGenerator.GetString("abcdefghijkmnopqrstuvwxyz", 6)}" +
        $"{RandomNumberGenerator.GetString("23456789", 4)}{RandomNumberGenerator.GetString("!@#%*?", 1)}";
}
