using Microsoft.EntityFrameworkCore;

namespace ProcureFlow.Application.Common;

public static class UserNames
{
    public static async Task<Dictionary<Guid, string>> NamesAsync(this IAppDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var distinct = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.Where(u => distinct.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
    }

    public static string Of(this Dictionary<Guid, string> names, Guid? id) =>
        id is { } key ? names.GetValueOrDefault(key, "Unknown user") : "System";
}
