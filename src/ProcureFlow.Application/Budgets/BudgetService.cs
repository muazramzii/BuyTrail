using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Common;

namespace ProcureFlow.Application.Budgets;

public sealed record BudgetDto(
    Guid Id, int FiscalYear, Guid DepartmentId, string DepartmentName, Guid CategoryId, string CategoryName,
    decimal Allocated, decimal Reserved, decimal Committed, decimal Spent, decimal Available, byte[] RowVersion);

public sealed record BudgetLedgerDto(
    long Sequence, BudgetLedgerType Type, decimal AllocatedDelta, decimal ReservedDelta, decimal CommittedDelta, decimal SpentDelta,
    decimal AvailableAfter, string DocumentType, Guid DocumentId, string DocumentReference, string Actor, string? Note, DateTimeOffset OccurredAt);

public sealed record BudgetReconciliation(bool IsBalanced, decimal Allocated, decimal Reserved, decimal Committed, decimal Spent);
public sealed record BudgetDetail(BudgetDto Budget, BudgetReconciliation Ledger);
public sealed record SaveBudgetRequest(int FiscalYear, Guid DepartmentId, Guid CategoryId, decimal Allocated, string? Note, byte[]? RowVersion);

public sealed class BudgetService(UseCase uc)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<BudgetDto>> ListAsync(ListQuery list, int? fiscalYear, Guid? categoryId, CancellationToken ct)
    {
        var query = Db.BudgetAllocations.AsNoTracking().VisibleTo(uc.User);
        if (fiscalYear is not null) query = query.Where(b => b.FiscalYear == fiscalYear);
        if (list.DepartmentId is { } department) query = query.Where(b => b.DepartmentId == department);
        if (categoryId is not null) query = query.Where(b => b.CategoryId == categoryId);
        if (list.Term is { } term) query = query.Where(b => b.Department!.Name.Contains(term) || b.Category!.Name.Contains(term));
        return await query.SortBy(list.Sort, "department", new()
        {
            ["department"] = b => b.Department!.Name,
            ["category"] = b => b.Category!.Name,
            ["allocated"] = b => b.Allocated,
            ["available"] = b => b.Allocated - b.Reserved - b.Committed - b.Spent,
            ["spent"] = b => b.Spent
        }).ThenBy(b => b.Category!.Name).Select(Projection).ToPageAsync(list, ct);
    }

    public async Task<BudgetDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var budget = await Db.BudgetAllocations.AsNoTracking().VisibleTo(uc.User).Where(b => b.Id == id).Select(Projection)
            .FirstOrDefaultAsync(ct) ?? throw Fail.NotFound("Budget");
        return new BudgetDetail(budget, await ReconcileAsync(budget, ct));
    }

    public async Task<PagedResult<BudgetLedgerDto>> LedgerAsync(Guid id, ListQuery list, CancellationToken ct)
    {
        if (!await Db.BudgetAllocations.VisibleTo(uc.User).AnyAsync(b => b.Id == id, ct)) throw Fail.NotFound("Budget");
        return await Db.BudgetLedgerEntries.AsNoTracking().Where(e => e.BudgetAllocationId == id).OrderByDescending(e => e.Sequence)
            .Select(e => new BudgetLedgerDto(e.Sequence, e.Type, e.AllocatedDelta, e.ReservedDelta, e.CommittedDelta, e.SpentDelta,
                e.AvailableAfter, e.DocumentType, e.DocumentId, e.DocumentReference,
                Db.Users.Where(u => u.Id == e.ActorId).Select(u => u.DisplayName).FirstOrDefault() ?? "System", e.Note, e.OccurredAt))
            .ToPageAsync(list, ct);
    }

    public Task<BudgetDto> CreateAsync(SaveBudgetRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        if (!await Db.FiscalYears.AnyAsync(f => f.Year == request.FiscalYear, ct)) throw Fail.Validation("fiscalYear", "Create this fiscal year first.");
        if (!await Db.Departments.AnyAsync(d => d.Id == request.DepartmentId && d.IsActive, ct)) throw Fail.Validation("departmentId", "Choose an active department.");
        if (!await Db.Categories.AnyAsync(c => c.Id == request.CategoryId && c.IsActive, ct)) throw Fail.Validation("categoryId", "Choose an active category.");
        if (await Db.BudgetAllocations.AnyAsync(b => b.FiscalYear == request.FiscalYear && b.DepartmentId == request.DepartmentId && b.CategoryId == request.CategoryId, ct))
            throw Fail.Conflict("budget.exists", "This department and category already have a budget for the year.");
        var budget = new BudgetAllocation(request.FiscalYear, request.DepartmentId, request.CategoryId);
        Db.BudgetAllocations.Add(budget);
        budget.SetAllocation(request.Allocated, Source("Budget", budget.Id, $"FY{request.FiscalYear}", request.Note));
        await uc.CommitStepAsync("budget.created", budget, $"FY{request.FiscalYear}", ct, request.Note);
        return (await GetAsync(budget.Id, ct)).Budget;
    }, ct);

    public Task<BudgetDto> UpdateAsync(Guid id, SaveBudgetRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var budget = await LoadLockedAsync(id, ct);
        UseCase.Expect(budget, request.RowVersion);
        if (string.IsNullOrWhiteSpace(request.Note)) throw Fail.Validation("note", "Say why the allocation is changing.");
        budget.SetAllocation(request.Allocated, Source("Budget", budget.Id, $"FY{budget.FiscalYear}", request.Note));
        await uc.CommitStepAsync("budget.changed", budget, $"FY{budget.FiscalYear}", ct, request.Note);
        return (await GetAsync(budget.Id, ct)).Budget;
    }, ct);

    /// <summary>Loads an allocation under an update lock. Always the last lock a command takes, to avoid deadlocks.</summary>
    public async Task<BudgetAllocation> LoadLockedAsync(Guid id, CancellationToken ct)
    {
        await Db.LockAsync<BudgetAllocation>(id, ct);
        return await Db.BudgetAllocations.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw Fail.NotFound("Budget");
    }

    public BudgetSource Source(string documentType, Guid documentId, string reference, string? note = null) =>
        new(documentType, documentId, reference, uc.User.UserId, uc.Now, uc.User.CorrelationId, note);

    private async Task<BudgetReconciliation> ReconcileAsync(BudgetDto budget, CancellationToken ct)
    {
        var sums = await Db.BudgetLedgerEntries.Where(e => e.BudgetAllocationId == budget.Id).GroupBy(_ => 1)
            .Select(g => new
            {
                Allocated = g.Sum(e => e.AllocatedDelta),
                Reserved = g.Sum(e => e.ReservedDelta),
                Committed = g.Sum(e => e.CommittedDelta),
                Spent = g.Sum(e => e.SpentDelta)
            }).FirstOrDefaultAsync(ct);
        var (a, r, c, s) = sums is null ? (0m, 0m, 0m, 0m) : (sums.Allocated, sums.Reserved, sums.Committed, sums.Spent);
        return new BudgetReconciliation(a == budget.Allocated && r == budget.Reserved && c == budget.Committed && s == budget.Spent, a, r, c, s);
    }

    private static readonly System.Linq.Expressions.Expression<Func<BudgetAllocation, BudgetDto>> Projection = b =>
        new BudgetDto(b.Id, b.FiscalYear, b.DepartmentId, b.Department!.Name, b.CategoryId, b.Category!.Name, b.Allocated, b.Reserved,
            b.Committed, b.Spent, b.Allocated - b.Reserved - b.Committed - b.Spent, b.RowVersion);
}
