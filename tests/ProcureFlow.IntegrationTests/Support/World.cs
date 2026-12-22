using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProcureFlow.Application.Identity;
using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.IntegrationTests.Support;

/// <summary>One department with its own budget, people and suppliers.</summary>
public sealed class World
{
    private static readonly SemaphoreSlim YearGate = new(1, 1);
    private readonly string _tag = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    public Department Department { get; private set; } = null!;
    public CostCentre CostCentre { get; private set; } = null!;
    public Category Category { get; private set; } = null!;
    public Unit Unit { get; private set; } = null!;
    public Guid BudgetId { get; private set; }
    public IReadOnlyList<Supplier> Suppliers { get; private set; } = [];

    public Actor Employee { get; private set; } = null!;
    public Actor Manager { get; private set; } = null!;
    public Actor Alternate { get; private set; } = null!;
    public Actor FinanceOfficer { get; private set; } = null!;
    public Actor FinanceManager { get; private set; } = null!;
    public Actor Procurement { get; private set; } = null!;
    public Actor Receiver { get; private set; } = null!;
    public Actor Auditor { get; private set; } = null!;
    public Actor Admin { get; private set; } = null!;
    public IReadOnlyList<Actor> SupplierUsers { get; private set; } = [];

    public static async Task<World> CreateAsync(decimal budget = 100_000m)
    {
        var world = new World();
        await world.BuildAsync(budget);
        return world;
    }

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));

    private async Task BuildAsync(decimal budget)
    {
        await EnsureFiscalYearAsync();
        var users = new List<AppUser>();
        await TestHost.Instance.DbAsync(async db =>
        {
            Department = new Department { Code = "D" + _tag, Name = "Department " + _tag };
            CostCentre = new CostCentre { Code = "C" + _tag, Name = "Cost centre " + _tag, DepartmentId = Department.Id };
            Category = new Category { Code = "G" + _tag, Name = "Category " + _tag };
            Unit = new Unit { Code = "U" + _tag, Name = "Unit " + _tag };
            Suppliers = [.. Enumerable.Range(1, 3).Select(n =>
            {
                var supplier = new Supplier
                {
                    Code = $"S{n}{_tag}", Name = $"Supplier {n} {_tag}", RegistrationNo = $"R{n}{_tag}", TaxNo = $"T{n}{_tag}", ContactName = "Contact",
                    Email = $"s{n}.{_tag}@example.test", Phone = "0300000000", Address = "1 Test Road"
                };
                supplier.SetCategories([Category.Id]);
                return supplier;
            })];
            db.AddRange(Department, CostCentre, Category, Unit);
            db.AddRange(Suppliers);
            await db.SaveChangesAsync();

            var roles = await db.Roles.ToDictionaryAsync(r => r.Name!, r => r.Id);
            AppUser Add(string role, Guid? departmentId, int n = 1)
            {
                var email = $"{role}{n}.{_tag}@example.test".ToLowerInvariant();
                var user = new AppUser
                {
                    Id = Guid.CreateVersion7(),
                    UserName = email,
                    NormalizedUserName = email.ToUpperInvariant(),
                    Email = email,
                    NormalizedEmail = email.ToUpperInvariant(),
                    DisplayName = $"{role} {n} {_tag}",
                    DepartmentId = departmentId,
                    IsActive = true,
                    CreatedAt = DateTimeOffset.UtcNow,
                    SecurityStamp = Guid.NewGuid().ToString("N"),
                    LockoutEnabled = true
                };
                db.Users.Add(user);
                db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roles[role] });
                users.Add(user);
                return user;
            }
            Add(Roles.Employee, Department.Id);
            var manager = Add(Roles.DepartmentManager, Department.Id);
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = manager.Id, RoleId = roles[Roles.Employee] });
            var alternate = Add(Roles.DepartmentManager, Department.Id, 2);
            Add(Roles.FinanceOfficer, Department.Id);
            Add(Roles.FinanceManager, Department.Id);
            Add(Roles.ProcurementOfficer, Department.Id);
            var receiver = Add(Roles.ReceivingOfficer, Department.Id);
            Add(Roles.Auditor, Department.Id);
            Add(Roles.Admin, Department.Id);
            for (var i = 0; i < Suppliers.Count; i++)
            {
                var user = Add(Roles.Supplier, null, i + 1);
                db.SupplierUsers.Add(new SupplierUser { UserId = user.Id, SupplierId = Suppliers[i].Id });
            }
            await db.SaveChangesAsync();
            Department.ManagerId = manager.Id;
            Department.AlternateApproverId = alternate.Id;
            db.ReceivingAssignments.Add(new ReceivingAssignment { UserId = receiver.Id, DepartmentId = Department.Id });
            await db.SaveChangesAsync();
            return 0;
        });
        var actors = await Task.WhenAll(users.Select(Actor.SignInAsync));
        (Employee, Manager, Alternate, FinanceOfficer, FinanceManager) = (actors[0], actors[1], actors[2], actors[3], actors[4]);
        (Procurement, Receiver, Auditor, Admin) = (actors[5], actors[6], actors[7], actors[8]);
        SupplierUsers = actors[9..];
        BudgetId = await AddBudgetAsync(budget);
    }

    private async Task<Guid> AddBudgetAsync(decimal amount) => (await Admin.PostAsync<Application.Budgets.BudgetDto>("/budgets",
        new Application.Budgets.SaveBudgetRequest(Today.Year, Department.Id, Category.Id, amount, "Test allocation", null))).Id;

    public Task<BudgetAllocation> BudgetAsync() => TestHost.Instance.DbAsync(db => db.BudgetAllocations.AsNoTracking().FirstAsync(b => b.Id == BudgetId));

    public async Task AssertBudgetAsync(decimal available, decimal reserved = 0, decimal committed = 0, decimal spent = 0)
    {
        var b = await BudgetAsync();
        Assert.Equal((available, reserved, committed, spent), (b.Available, b.Reserved, b.Committed, b.Spent));
        var detail = await FinanceOfficer.GetAsync<Application.Budgets.BudgetDetail>($"/budgets/{BudgetId}");
        Assert.True(detail.Ledger.IsBalanced, "The ledger does not add up to the allocation balances.");
    }

    private static async Task EnsureFiscalYearAsync()
    {
        await YearGate.WaitAsync();
        try
        {
            await TestHost.Instance.DbAsync(async db =>
            {
                var year = Today.Year;
                if (await db.FiscalYears.AnyAsync(f => f.Year == year)) return 0;
                db.FiscalYears.Add(new FiscalYear { Year = year, StartDate = new DateOnly(year, 1, 1), EndDate = new DateOnly(year, 12, 31), IsOpen = true });
                return await db.SaveChangesAsync();
            });
        }
        finally
        {
            YearGate.Release();
        }
    }
}
