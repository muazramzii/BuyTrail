using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.Infrastructure.Identity;

/// <summary>Scoped identity of the caller. Starts as the system user, for jobs and startup work.</summary>
public sealed class CurrentUser : ICurrentUser
{
    private static readonly HashSet<string> NoText = [];
    private static readonly HashSet<Guid> NoIds = [];

    public Guid UserId { get; private set; }
    public string DisplayName { get; private set; } = "System";
    public bool IsSystem => UserId == Guid.Empty;
    public Guid? SessionId { get; private set; }
    public IReadOnlySet<string> Roles { get; private set; } = NoText;
    public IReadOnlySet<string> Permissions { get; private set; } = NoText;
    public Guid? DepartmentId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public IReadOnlySet<Guid> ManagedDepartmentIds { get; private set; } = NoIds;
    public IReadOnlySet<Guid> ReceivingDepartmentIds { get; private set; } = NoIds;
    public string CorrelationId { get; set; } = Guid.NewGuid().ToString("N");
    public string? IdempotencyKey { get; set; }
    public bool MustChangePassword { get; private set; }

    internal void Become(Guid userId, string name, Guid? sessionId, IReadOnlySet<string> roles, Guid? departmentId, Guid? supplierId,
        IReadOnlySet<Guid> managed, IReadOnlySet<Guid> receiving, bool mustChangePassword)
    {
        UserId = userId;
        DisplayName = name;
        SessionId = sessionId;
        Roles = roles;
        Permissions = Application.Common.Permissions.For(roles);
        DepartmentId = departmentId;
        SupplierId = supplierId;
        ManagedDepartmentIds = managed;
        ReceivingDepartmentIds = receiving;
        MustChangePassword = mustChangePassword;
    }
}

/// <summary>Reads roles and scope from the database on every request, so revoking access takes effect at once.</summary>
public sealed class CurrentUserLoader(AppDbContext db, CurrentUser current, TimeProvider clock)
{
    public async Task<bool> LoadSessionAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!await db.UserSessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now, ct)) return false;
        return await LoadAsync(userId, sessionId, ct);
    }

    public async Task<bool> LoadAsync(Guid userId, Guid? sessionId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.IsActive).Select(u => new
        {
            u.DisplayName,
            u.DepartmentId,
            u.MustChangePassword,
            Roles = db.UserRoles.Where(ur => ur.UserId == u.Id).Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!).ToList(),
            SupplierId = db.SupplierUsers.Where(s => s.UserId == u.Id).Select(s => (Guid?)s.SupplierId).FirstOrDefault(),
            Managed = db.Departments.Where(d => d.ManagerId == u.Id || d.AlternateApproverId == u.Id).Select(d => d.Id).ToList(),
            Receiving = db.ReceivingAssignments.Where(a => a.UserId == u.Id).Select(a => a.DepartmentId).ToList()
        }).FirstOrDefaultAsync(ct);
        if (user is null) return false;
        var roles = user.Roles.ToHashSet();
        current.Become(userId, user.DisplayName, sessionId, roles, user.DepartmentId, user.SupplierId,
            roles.Contains(Domain.Security.Roles.DepartmentManager) ? user.Managed.ToHashSet() : [],
            roles.Contains(Domain.Security.Roles.ReceivingOfficer) ? user.Receiving.ToHashSet() : [], user.MustChangePassword);
        return true;
    }
}
