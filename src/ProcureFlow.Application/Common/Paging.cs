using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace ProcureFlow.Application.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>Common list parameters. Sort takes a field name, prefixed with "-" for descending.</summary>
public record ListQuery
{
    public int? Page { get; init; }
    public int? PageSize { get; init; }
    public string? Search { get; init; }
    public string? Sort { get; init; }
    public string? Status { get; init; }
    public Guid? DepartmentId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }

    public string? Term => string.IsNullOrWhiteSpace(Search) ? null : Search.Trim();

    /// <summary>Parses a comma separated status filter, ignoring names that do not exist.</summary>
    public T[] Statuses<T>() where T : struct, Enum => Status is null ? [] :
        [.. Status.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Enum.TryParse<T>(s, true, out var v) ? v : (T?)null).OfType<T>()];
}

public static class QueryExtensions
{
    public static async Task<PagedResult<T>> ToPageAsync<T>(this IQueryable<T> query, ListQuery list, CancellationToken ct)
    {
        var page = Math.Max(1, list.Page ?? 1);
        var size = Math.Clamp(list.PageSize ?? 20, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<T>(items, page, size, total);
    }

    public static IOrderedQueryable<T> SortBy<T>(this IQueryable<T> query, string? sort, string fallback,
        Dictionary<string, Expression<Func<T, object?>>> fields)
    {
        var descending = sort?.StartsWith('-') ?? false;
        var name = sort?.TrimStart('-') ?? "";
        if (!fields.TryGetValue(name, out var key))
        {
            descending = fallback.StartsWith('-');
            key = fields[fallback.TrimStart('-')];
        }
        return descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }
}
