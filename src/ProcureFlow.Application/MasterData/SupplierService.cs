using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;

namespace ProcureFlow.Application.MasterData;

public sealed record SupplierDto(
    Guid Id, string Code, string Name, string RegistrationNo, string TaxNo, string ContactName, string Email, string Phone, string Address,
    SupplierStatus Status, IReadOnlyList<Guid> CategoryIds, IReadOnlyList<string> CategoryNames, int UserCount, byte[] RowVersion);

public sealed record SaveSupplierRequest(
    string? Code, string? Name, string? RegistrationNo, string? TaxNo, string? ContactName, string? Email, string? Phone, string? Address,
    SupplierStatus Status, IReadOnlyList<Guid>? CategoryIds, byte[]? RowVersion);

public sealed class SupplierService(UseCase uc)
{
    private IAppDbContext Db => uc.Db;

    public async Task<PagedResult<SupplierDto>> ListAsync(ListQuery list, Guid? categoryId, CancellationToken ct)
    {
        var query = Db.Suppliers.AsNoTracking();
        if (list.Statuses<SupplierStatus>() is { Length: > 0 } statuses) query = query.Where(s => statuses.Contains(s.Status));
        if (categoryId is not null) query = query.Where(s => s.Categories.Any(c => c.CategoryId == categoryId));
        if (list.Term is { } term) query = query.Where(s => s.Name.Contains(term) || s.Code.Contains(term) || s.RegistrationNo.Contains(term));
        return await Project(query.SortBy(list.Sort, "name", new()
        {
            ["name"] = s => s.Name,
            ["code"] = s => s.Code,
            ["status"] = s => s.Status
        })).ToPageAsync(list, ct);
    }

    public async Task<SupplierDto> GetAsync(Guid id, CancellationToken ct) =>
        await Project(Db.Suppliers.AsNoTracking().Where(s => s.Id == id)).FirstOrDefaultAsync(ct) ?? throw Fail.NotFound("Supplier");

    public Task<SupplierDto> CreateAsync(SaveSupplierRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var supplier = new Supplier();
        await ApplyAsync(supplier, request, ct);
        Db.Suppliers.Add(supplier);
        await uc.CommitStepAsync("supplier.created", supplier, supplier.Code, ct);
        return await GetAsync(supplier.Id, ct);
    }, ct);

    public Task<SupplierDto> UpdateAsync(Guid id, SaveSupplierRequest request, CancellationToken ct) => uc.RunAsync(async () =>
    {
        var supplier = await Db.Suppliers.Include(s => s.Categories).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw Fail.NotFound("Supplier");
        UseCase.Expect(supplier, request.RowVersion);
        await ApplyAsync(supplier, request, ct);
        await uc.CommitStepAsync("supplier.updated", supplier, supplier.Code, ct);
        return await GetAsync(id, ct);
    }, ct);

    private async Task ApplyAsync(Supplier supplier, SaveSupplierRequest r, CancellationToken ct)
    {
        var code = r.Code?.Trim().ToUpperInvariant() ?? "";
        var registration = r.RegistrationNo?.Trim() ?? "";
        var categories = (r.CategoryIds ?? []).Distinct().ToList();
        new Validator()
            .Text(code, "code", "Code", 20).Text(r.Name, "name", "Name", 200).Text(registration, "registrationNo", "Registration number", 50)
            .Text(r.TaxNo, "taxNo", "Tax number", 50, required: false).Text(r.ContactName, "contactName", "Contact name", 150)
            .Text(r.Email, "email", "Email", 200).Check(r.Email?.Contains('@') ?? false, "email", "Enter a valid email address.")
            .Text(r.Phone, "phone", "Phone", 40).Text(r.Address, "address", "Address", 500)
            .Check(categories.Count > 0, "categoryIds", "Choose at least one category this supplier can quote for.")
            .Check(await Db.Categories.CountAsync(c => categories.Contains(c.Id), ct) == categories.Count, "categoryIds", "One of the categories does not exist.")
            .Check(!await Db.Suppliers.AnyAsync(s => s.Id != supplier.Id && s.Code == code, ct), "code", "Another supplier uses this code.")
            .Check(!await Db.Suppliers.AnyAsync(s => s.Id != supplier.Id && s.RegistrationNo == registration, ct), "registrationNo", "Another supplier has this registration number.")
            .ThrowIfInvalid();
        supplier.Code = code;
        supplier.Name = r.Name!.Trim();
        supplier.RegistrationNo = registration;
        supplier.TaxNo = r.TaxNo?.Trim() ?? "";
        supplier.ContactName = r.ContactName!.Trim();
        supplier.Email = r.Email!.Trim();
        supplier.Phone = r.Phone!.Trim();
        supplier.Address = r.Address!.Trim();
        supplier.Status = r.Status;
        supplier.SetCategories(categories);
    }

    private IQueryable<SupplierDto> Project(IQueryable<Supplier> query) => query.Select(s => new SupplierDto(s.Id, s.Code, s.Name, s.RegistrationNo,
        s.TaxNo, s.ContactName, s.Email, s.Phone, s.Address, s.Status, s.Categories.Select(c => c.CategoryId).ToList(),
        Db.Categories.Where(c => s.Categories.Any(x => x.CategoryId == c.Id)).OrderBy(c => c.Name).Select(c => c.Name).ToList(),
        Db.SupplierUsers.Count(u => u.SupplierId == s.Id), s.RowVersion));
}
