using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.Application.MasterData;

public sealed record DepartmentDto(Guid Id, string Code, string Name, Guid? ManagerId, string? ManagerName, Guid? AlternateApproverId, string? AlternateApproverName, bool IsActive, byte[] RowVersion);
public sealed record SaveDepartmentRequest(string? Code, string? Name, Guid? ManagerId, Guid? AlternateApproverId, bool IsActive, byte[]? RowVersion);
public sealed record CostCentreDto(Guid Id, string Code, string Name, Guid DepartmentId, string DepartmentName, bool IsActive, byte[] RowVersion);
public sealed record SaveCostCentreRequest(string? Code, string? Name, Guid DepartmentId, bool IsActive, byte[]? RowVersion);
public sealed record NamedDto(Guid Id, string Code, string Name, bool IsActive, byte[] RowVersion);
public sealed record SaveNamedRequest(string? Code, string? Name, bool IsActive, byte[]? RowVersion);
public sealed record FiscalYearDto(Guid Id, int Year, DateOnly StartDate, DateOnly EndDate, bool IsOpen, byte[] RowVersion);
public sealed record SaveFiscalYearRequest(int Year, DateOnly StartDate, DateOnly EndDate, bool IsOpen, byte[]? RowVersion);
public sealed record ThresholdDto(Guid Id, ApprovalDocumentType DocumentType, decimal MinimumAmount, string Role, string StepName, bool IsActive, byte[] RowVersion);
public sealed record SaveThresholdRequest(ApprovalDocumentType DocumentType, decimal MinimumAmount, string? Role, string? StepName, bool IsActive, byte[]? RowVersion);

public sealed record LookupItem(Guid Id, string Code, string Name);
public sealed record CostCentreLookup(Guid Id, string Code, string Name, Guid DepartmentId);
public sealed record Lookups(
    IReadOnlyList<LookupItem> Departments, IReadOnlyList<CostCentreLookup> CostCentres, IReadOnlyList<LookupItem> Categories,
    IReadOnlyList<LookupItem> Units, IReadOnlyList<int> FiscalYears);

public sealed class MasterDataService(UseCase uc)
{
    private static readonly string[] ThresholdRoles = [Roles.FinanceOfficer, Roles.FinanceManager];

    private IAppDbContext Db => uc.Db;

    public async Task<Lookups> LookupsAsync(CancellationToken ct) => new(
        await Db.Departments.Where(d => d.IsActive).OrderBy(d => d.Name).Select(d => new LookupItem(d.Id, d.Code, d.Name)).ToListAsync(ct),
        await Db.CostCentres.Where(c => c.IsActive).OrderBy(c => c.Code).Select(c => new CostCentreLookup(c.Id, c.Code, c.Name, c.DepartmentId)).ToListAsync(ct),
        await Db.Categories.Where(c => c.IsActive).OrderBy(c => c.Name).Select(c => new LookupItem(c.Id, c.Code, c.Name)).ToListAsync(ct),
        await Db.Units.Where(u => u.IsActive).OrderBy(u => u.Name).Select(u => new LookupItem(u.Id, u.Code, u.Name)).ToListAsync(ct),
        await Db.FiscalYears.OrderByDescending(f => f.Year).Select(f => f.Year).ToListAsync(ct));

    public async Task<IReadOnlyList<DepartmentDto>> DepartmentsAsync(CancellationToken ct) =>
        await Db.Departments.AsNoTracking().OrderBy(d => d.Name).Select(d => new DepartmentDto(d.Id, d.Code, d.Name, d.ManagerId,
            Db.Users.Where(u => u.Id == d.ManagerId).Select(u => u.DisplayName).FirstOrDefault(), d.AlternateApproverId,
            Db.Users.Where(u => u.Id == d.AlternateApproverId).Select(u => u.DisplayName).FirstOrDefault(), d.IsActive, d.RowVersion)).ToListAsync(ct);

    public Task<DepartmentDto> SaveDepartmentAsync(Guid? id, SaveDepartmentRequest r, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var department = await LoadAsync(Db.Departments, id, r.RowVersion, ct);
        var code = Code(r.Code);
        new Validator().Text(code, "code", "Code", 20).Text(r.Name, "name", "Name", 100)
            .Check(!await Db.Departments.AnyAsync(d => d.Code == code && d.Id != department.Id, ct), "code", "Another department uses this code.")
            .Check(r.ManagerId is null || await HoldsRoleAsync(r.ManagerId.Value, ct), "managerId", "The manager must be an active user with the Department Manager role.")
            .Check(r.AlternateApproverId is null || await HoldsRoleAsync(r.AlternateApproverId.Value, ct), "alternateApproverId", "The alternate must be an active user with the Department Manager role.")
            .Check(r.ManagerId is null || r.ManagerId != r.AlternateApproverId, "alternateApproverId", "Choose someone other than the manager.")
            .ThrowIfInvalid();
        var formerManager = department.ManagerId;
        department.Code = code;
        department.Name = r.Name!.Trim();
        department.ManagerId = r.ManagerId;
        department.AlternateApproverId = r.AlternateApproverId;
        department.IsActive = r.IsActive;
        if (id is not null && formerManager is { } former && former != r.ManagerId) await ReassignApprovalsAsync(department, former, ct);
        await uc.CommitStepAsync(id is null ? "department.created" : "department.updated", department, code, ct);
        return (await DepartmentsAsync(ct)).First(d => d.Id == department.Id);
    }, ct);

    public async Task<IReadOnlyList<CostCentreDto>> CostCentresAsync(CancellationToken ct) =>
        await Db.CostCentres.AsNoTracking().OrderBy(c => c.Code)
            .Select(c => new CostCentreDto(c.Id, c.Code, c.Name, c.DepartmentId, c.Department!.Name, c.IsActive, c.RowVersion)).ToListAsync(ct);

    public Task<CostCentreDto> SaveCostCentreAsync(Guid? id, SaveCostCentreRequest r, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var centre = await LoadAsync(Db.CostCentres, id, r.RowVersion, ct);
        var code = Code(r.Code);
        new Validator().Text(code, "code", "Code", 20).Text(r.Name, "name", "Name", 100)
            .Check(await Db.Departments.AnyAsync(d => d.Id == r.DepartmentId, ct), "departmentId", "Choose a department.")
            .Check(!await Db.CostCentres.AnyAsync(c => c.Code == code && c.Id != centre.Id, ct), "code", "Another cost centre uses this code.").ThrowIfInvalid();
        (centre.Code, centre.Name, centre.DepartmentId, centre.IsActive) = (code, r.Name!.Trim(), r.DepartmentId, r.IsActive);
        await uc.CommitStepAsync(id is null ? "cost_centre.created" : "cost_centre.updated", centre, code, ct);
        return (await CostCentresAsync(ct)).First(c => c.Id == centre.Id);
    }, ct);

    public async Task<IReadOnlyList<NamedDto>> CategoriesAsync(CancellationToken ct) =>
        await Db.Categories.AsNoTracking().OrderBy(c => c.Name).Select(c => new NamedDto(c.Id, c.Code, c.Name, c.IsActive, c.RowVersion)).ToListAsync(ct);

    public Task<NamedDto> SaveCategoryAsync(Guid? id, SaveNamedRequest r, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var category = await LoadAsync(Db.Categories, id, r.RowVersion, ct);
        var code = Code(r.Code);
        new Validator().Text(code, "code", "Code", 20).Text(r.Name, "name", "Name", 100)
            .Check(!await Db.Categories.AnyAsync(c => c.Code == code && c.Id != category.Id, ct), "code", "Another category uses this code.").ThrowIfInvalid();
        (category.Code, category.Name, category.IsActive) = (code, r.Name!.Trim(), r.IsActive);
        await uc.CommitStepAsync(id is null ? "category.created" : "category.updated", category, code, ct);
        return new NamedDto(category.Id, category.Code, category.Name, category.IsActive, category.RowVersion);
    }, ct);

    public async Task<IReadOnlyList<NamedDto>> UnitsAsync(CancellationToken ct) =>
        await Db.Units.AsNoTracking().OrderBy(c => c.Name).Select(c => new NamedDto(c.Id, c.Code, c.Name, c.IsActive, c.RowVersion)).ToListAsync(ct);

    public Task<NamedDto> SaveUnitAsync(Guid? id, SaveNamedRequest r, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var unit = await LoadAsync(Db.Units, id, r.RowVersion, ct);
        var code = Code(r.Code);
        new Validator().Text(code, "code", "Code", 20).Text(r.Name, "name", "Name", 100)
            .Check(!await Db.Units.AnyAsync(c => c.Code == code && c.Id != unit.Id, ct), "code", "Another unit uses this code.").ThrowIfInvalid();
        (unit.Code, unit.Name, unit.IsActive) = (code, r.Name!.Trim(), r.IsActive);
        await uc.CommitStepAsync(id is null ? "unit.created" : "unit.updated", unit, code, ct);
        return new NamedDto(unit.Id, unit.Code, unit.Name, unit.IsActive, unit.RowVersion);
    }, ct);

    public async Task<IReadOnlyList<FiscalYearDto>> FiscalYearsAsync(CancellationToken ct) =>
        await Db.FiscalYears.AsNoTracking().OrderByDescending(f => f.Year)
            .Select(f => new FiscalYearDto(f.Id, f.Year, f.StartDate, f.EndDate, f.IsOpen, f.RowVersion)).ToListAsync(ct);

    public Task<FiscalYearDto> SaveFiscalYearAsync(Guid? id, SaveFiscalYearRequest r, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var year = await LoadAsync(Db.FiscalYears, id, r.RowVersion, ct);
        new Validator()
            .Check(r.Year is >= 2000 and <= 2100, "year", "Enter a year between 2000 and 2100.")
            .Check(id is null || year.Year == r.Year, "year", "The year cannot change after it is created.")
            .Check(r.EndDate > r.StartDate, "endDate", "The end date must be after the start date.")
            .Check(!await Db.FiscalYears.AnyAsync(f => f.Year == r.Year && f.Id != year.Id, ct), "year", "This fiscal year already exists.")
            .Check(!await Db.FiscalYears.AnyAsync(f => f.Id != year.Id && f.StartDate <= r.EndDate && f.EndDate >= r.StartDate, ct), "startDate", "These dates overlap another fiscal year.")
            .ThrowIfInvalid();
        (year.Year, year.StartDate, year.EndDate, year.IsOpen) = (r.Year, r.StartDate, r.EndDate, r.IsOpen);
        await uc.CommitStepAsync(id is null ? "fiscal_year.created" : "fiscal_year.updated", year, r.Year.ToString(), ct);
        return new FiscalYearDto(year.Id, year.Year, year.StartDate, year.EndDate, year.IsOpen, year.RowVersion);
    }, ct);

    public async Task<IReadOnlyList<ThresholdDto>> ThresholdsAsync(CancellationToken ct) =>
        await Db.ApprovalThresholds.AsNoTracking().OrderBy(t => t.DocumentType).ThenBy(t => t.MinimumAmount)
            .Select(t => new ThresholdDto(t.Id, t.DocumentType, t.MinimumAmount, t.Role, t.StepName, t.IsActive, t.RowVersion)).ToListAsync(ct);

    public Task<ThresholdDto> SaveThresholdAsync(Guid? id, SaveThresholdRequest r, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var threshold = await LoadAsync(Db.ApprovalThresholds, id, r.RowVersion, ct);
        new Validator()
            .Check(r.DocumentType is ApprovalDocumentType.Requisition or ApprovalDocumentType.Award or ApprovalDocumentType.PurchaseOrder,
                "documentType", "Thresholds apply to requisitions, awards and purchase orders.")
            .Check(r.MinimumAmount >= 0, "minimumAmount", "The amount must be zero or more.")
            .Check(ThresholdRoles.Contains(r.Role), "role", "Choose Finance Officer or Finance Manager.")
            .Text(r.StepName, "stepName", "Step name", 100).ThrowIfInvalid();
        (threshold.DocumentType, threshold.MinimumAmount, threshold.Role, threshold.StepName, threshold.IsActive) =
            (r.DocumentType, r.MinimumAmount, r.Role!, r.StepName!.Trim(), r.IsActive);
        await uc.CommitStepAsync(id is null ? "threshold.created" : "threshold.updated", threshold, threshold.StepName, ct);
        return new ThresholdDto(threshold.Id, threshold.DocumentType, threshold.MinimumAmount, threshold.Role, threshold.StepName, threshold.IsActive, threshold.RowVersion);
    }, ct);

    private static string Code(string? code) => code?.Trim().ToUpperInvariant() ?? "";

    private static async Task<T> LoadAsync<T>(DbSet<T> set, Guid? id, byte[]? rowVersion, CancellationToken ct) where T : Aggregate, new()
    {
        if (id is null)
        {
            var created = new T();
            set.Add(created);
            return created;
        }
        var entity = await set.FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw Fail.NotFound(typeof(T).Name);
        UseCase.Expect(entity, rowVersion);
        return entity;
    }

    private Task<bool> HoldsRoleAsync(Guid userId, CancellationToken ct) => Db.Users.AnyAsync(u => u.Id == userId && u.IsActive
        && Db.UserRoles.Any(ur => ur.UserId == userId && Db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.DepartmentManager)), ct);

    /// <summary>Moves open approvals to the new manager, or to the alternate when the new manager raised the request.</summary>
    private async Task ReassignApprovalsAsync(Department department, Guid former, CancellationToken ct)
    {
        var open = await Db.ApprovalInstances.Include(a => a.Steps)
            .Where(a => a.DepartmentId == department.Id && a.Status == ApprovalStatus.Pending && a.Steps.Any(s => s.AssigneeId == former)).ToListAsync(ct);
        foreach (var approval in open)
        {
            var next = new[] { department.ManagerId, department.AlternateApproverId }
                .FirstOrDefault(u => u is not null && u != approval.RequesterId && u != approval.InitiatorId);
            if (next is null) throw Fail.Rule("department.approvals_open", $"{approval.DocumentReference} is waiting for the current manager. Name a replacement first.");
            approval.Reassign(former, next);
            uc.Notify.Users([next], "Approval reassigned to you", $"{approval.DocumentReference} \"{approval.Title}\" is waiting for you.", "/approvals");
        }
    }
}
