using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProcureFlow.Application.Budgets;
using ProcureFlow.Application.Identity;
using ProcureFlow.Application.MasterData;
using ProcureFlow.Application.Platform;
using ProcureFlow.Domain.Approvals;
using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Security;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.Infrastructure.Seeding;

public sealed record DemoAccount(string Email, string DisplayName, string Role);

/// <summary>
/// Fills an empty development database. Every document goes through the real application services as the
/// person who would do that step, so balances, approvals and history are exactly what the system produces.
/// </summary>
public sealed class DemoSeeder(IServiceScopeFactory scopes, AppDbContext db, IConfiguration configuration, ILogger<DemoSeeder> log)
{
    private const string Mail = "@procureflow.test";
    private const string Marker = "demo.seeded";

    private static readonly (string Email, string Name, string Department, string[] Roles)[] Staff =
    [
        ("employee" + Mail, "Aisyah Rahman", "IT", [Roles.Employee]),
        ("manager" + Mail, "Daniel Lim", "IT", [Roles.DepartmentManager, Roles.Employee]),
        ("finance" + Mail, "Kavitha Nair", "FIN", [Roles.FinanceOfficer]),
        ("financemanager" + Mail, "Hafiz Osman", "FIN", [Roles.FinanceManager]),
        ("procurement" + Mail, "Tan Mei Ling", "PRC", [Roles.ProcurementOfficer]),
        ("receiving" + Mail, "Farid Ismail", "OPS", [Roles.ReceivingOfficer]),
        ("auditor" + Mail, "Nurul Huda", "FIN", [Roles.Auditor]),
        ("admin" + Mail, "Ravi Kumar", "IT", [Roles.Admin]),
        ("employee.hr" + Mail, "Sarah Wong", "HR", [Roles.Employee]),
        ("manager.hr" + Mail, "Priya Menon", "HR", [Roles.DepartmentManager, Roles.Employee]),
        ("employee.ops" + Mail, "Amir Hakim", "OPS", [Roles.Employee]),
        ("manager.ops" + Mail, "Jason Lee", "OPS", [Roles.DepartmentManager, Roles.Employee]),
        ("director" + Mail, "Faridah Ahmad", "FIN", [Roles.DepartmentManager])
    ];

    private static readonly (string Code, string Name, string Contact, string Phone, string Address, string[] Categories)[] Vendors =
    [
        ("TECHNOVA", "TechNova Solutions", "Azlan Yusof", "03-5550 1201", "12 Jalan Teknologi 3, 47810 Petaling Jaya, Selangor", ["ITEQ", "SOFT"]),
        ("BYTEBRIDGE", "ByteBridge Supplies", "Chong Wei Han", "03-5550 1202", "8 Persiaran Multimedia, 63100 Cyberjaya, Selangor", ["ITEQ", "SOFT"]),
        ("KLCOMPUTING", "KL Computing Centre", "Siti Hajar", "03-5550 1203", "201 Jalan Imbi, 55100 Kuala Lumpur", ["ITEQ", "SOFT"]),
        ("PERDANA", "Perdana Office Supply", "Grace Ong", "03-5550 1204", "5 Jalan Kewajipan, 47600 Subang Jaya, Selangor", ["OFFC", "FURN"]),
        ("RUANGKERJA", "Ruang Kerja Interiors", "Imran Zaki", "07-555 1205", "33 Jalan Harmoni, 81100 Johor Bahru, Johor", ["OFFC", "FURN"]),
        ("TITAN", "Titan Material Handling", "Suresh Pillai", "03-5550 1206", "17 Jalan Perusahaan 2, 41400 Klang, Selangor", ["WHSE", "SAFE"]),
        ("SELAMAT", "Selamat Industrial Safety", "Lina Hassan", "04-555 1207", "9 Lorong Perindustrian, 14000 Bukit Mertajam, Pulau Pinang", ["WHSE", "SAFE"])
    ];

    public async Task<IReadOnlyList<DemoAccount>> AccountsAsync(CancellationToken ct)
    {
        var emails = Staff.Select(s => s.Email).Concat(Vendors.Select(v => SupplierEmail(v.Code))).ToList();
        var found = await db.Users.Where(u => emails.Contains(u.Email!)).Select(u => new
        {
            u.Email,
            u.DisplayName,
            Supplier = db.SupplierUsers.Where(s => s.UserId == u.Id).Select(s => s.Supplier!.Name).FirstOrDefault()
        }).ToListAsync(ct);
        return [.. found.OrderBy(u => emails.IndexOf(u.Email!)).Select(u => new DemoAccount(u.Email!, u.DisplayName,
            u.Supplier is null ? Label(Staff.Single(s => s.Email == u.Email)) : $"Supplier, {u.Supplier}"))];

        static string Label((string Email, string Name, string Department, string[] Roles) s) =>
            s.Roles[0] is Roles.Employee or Roles.DepartmentManager ? $"{Roles.Label(s.Roles[0])}, {s.Department}" : Roles.Label(s.Roles[0]);
    }

    public async Task SeedAsync(string dataPath, CancellationToken ct)
    {
        if (await db.AuditEvents.AnyAsync(a => a.Action == Marker, ct)) return;
        if (await db.Departments.AnyAsync(ct))
        {
            log.LogWarning("The database already has data, so demo data was not added. Drop the database to start again.");
            return;
        }
        log.LogInformation("Adding demo data. This takes about half a minute and happens once.");
        var now = DateTimeOffset.UtcNow;
        var year = now.ToOffset(TimeSpan.FromHours(8)).Year;
        await AddPeopleAndMasterDataAsync(year, await PasswordAsync(dataPath, ct), now.AddYears(-1), ct);
        await AddBudgetsAsync(year, ct);
        await new DemoStories(this, await DemoIndex.LoadAsync(db, ct), now, year).RunAsync();
        await DeliverNotificationsAsync(now, ct);
        await AsAsync("admin" + Mail, now, async s =>
        {
            var audit = s.GetRequiredService<Application.Common.AuditTrail>();
            audit.Event(Marker, "System", Guid.Empty, "Demo data", null);
            return await s.GetRequiredService<AppDbContext>().SaveChangesAsync(ct);
        });
        log.LogInformation("Demo data is ready.");
    }

    internal static string SupplierEmail(string code) => $"supplier.{code.ToLowerInvariant()}{Mail}";
    internal static string StaffEmail(string handle) => handle + Mail;

    /// <summary>Runs one step as one person at one moment, in its own scope, the way a request would.</summary>
    internal async Task<T> AsAsync<T>(string email, DateTimeOffset at, Func<IServiceProvider, Task<T>> step)
    {
        using var _ = SystemClock.Freeze(at);
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var userId = await services.GetRequiredService<AppDbContext>().Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        if (!await services.GetRequiredService<Identity.CurrentUserLoader>().LoadAsync(userId, null, default))
            throw new InvalidOperationException($"Demo user {email} could not be loaded.");
        services.GetRequiredService<Identity.CurrentUser>().IdempotencyKey = Guid.NewGuid().ToString();
        return await step(services);
    }

    private async Task<string> PasswordAsync(string dataPath, CancellationToken ct)
    {
        if (configuration["Seed:DemoPassword"] is { Length: > 0 } supplied) return supplied;
        var path = Path.Combine(dataPath, "demo-credentials.json");
        if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path, ct))?.GetValueOrDefault("password") is { Length: > 0 } saved)
            return saved;
        var password = UserService.TemporaryPassword();
        Directory.CreateDirectory(dataPath);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { password, note = "Every demo account uses this password. Development only." }), ct);
        log.LogInformation("Generated a demo password and saved it to {Path}.", path);
        return password;
    }

    private async Task AddPeopleAndMasterDataAsync(int year, string password, DateTimeOffset created, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var departments = new[] { ("IT", "Information Technology"), ("HR", "Human Resources"), ("OPS", "Operations"), ("FIN", "Finance"), ("PRC", "Procurement") }
            .ToDictionary(d => d.Item1, d => new Department { Code = d.Item1, Name = d.Item2 });
        var categories = new[] { ("ITEQ", "IT equipment"), ("SOFT", "Software and licences"), ("OFFC", "Office supplies"), ("FURN", "Furniture and fittings"),
            ("WHSE", "Warehouse equipment"), ("SAFE", "Safety and workwear") }.ToDictionary(c => c.Item1, c => new Category { Code = c.Item1, Name = c.Item2 });
        context.AddRange(departments.Values);
        context.AddRange(categories.Values);
        context.AddRange(new Unit { Code = "EA", Name = "Each" }, new Unit { Code = "SET", Name = "Set" }, new Unit { Code = "BOX", Name = "Box" },
            new Unit { Code = "PAIR", Name = "Pair" }, new Unit { Code = "LIC", Name = "Licence" });
        foreach (var (code, name, department) in new[] { ("IT-100", "Workplace technology", "IT"), ("IT-200", "Platforms and security", "IT"), ("HR-100", "People operations", "HR"),
                     ("HR-200", "Workplace and facilities", "HR"), ("OPS-100", "Shah Alam warehouse", "OPS"), ("OPS-200", "Health and safety", "OPS"),
                     ("FIN-100", "Finance operations", "FIN"), ("PRC-100", "Procurement office", "PRC") })
            context.Add(new CostCentre { Code = code, Name = name, DepartmentId = departments[department].Id });
        for (var y = year - 1; y <= year + 1; y++)
            context.Add(new FiscalYear { Year = y, StartDate = new DateOnly(y, 1, 1), EndDate = new DateOnly(y, 12, 31), IsOpen = true });
        context.Add(new ApprovalThreshold { DocumentType = ApprovalDocumentType.Requisition, MinimumAmount = 50_000m, Role = Roles.FinanceManager, StepName = "Executive approval" });
        var suppliers = Vendors.Select((v, i) =>
        {
            var supplier = new Supplier
            {
                Code = v.Code,
                Name = v.Name,
                RegistrationNo = $"DEMO-REG-{i + 1:000}",
                TaxNo = $"DEMO-TAX-{i + 1:000}",
                ContactName = v.Contact,
                Email = SupplierEmail(v.Code),
                Phone = v.Phone,
                Address = v.Address
            };
            supplier.SetCategories([.. v.Categories.Select(c => categories[c].Id)]);
            return supplier;
        }).ToList();
        context.AddRange(suppliers);
        await context.SaveChangesAsync(ct);

        var byEmail = new Dictionary<string, AppUser>();
        foreach (var s in Staff) byEmail[s.Email] = await AddUserAsync(s.Email, s.Name, departments[s.Department].Id, s.Roles);
        for (var i = 0; i < Vendors.Length; i++)
        {
            var user = await AddUserAsync(SupplierEmail(Vendors[i].Code), Vendors[i].Contact, null, [Roles.Supplier]);
            context.Add(new SupplierUser { UserId = user.Id, SupplierId = suppliers[i].Id });
        }
        foreach (var (code, manager) in new[] { ("IT", "manager"), ("HR", "manager.hr"), ("OPS", "manager.ops") })
        {
            departments[code].ManagerId = byEmail[manager + Mail].Id;
            departments[code].AlternateApproverId = byEmail["director" + Mail].Id;
        }
        foreach (var department in new[] { "IT", "HR", "OPS" })
            context.Add(new ReceivingAssignment { UserId = byEmail["receiving" + Mail].Id, DepartmentId = departments[department].Id });
        await context.SaveChangesAsync(ct);

        async Task<AppUser> AddUserAsync(string email, string name, Guid? departmentId, string[] roles)
        {
            var user = new AppUser { Email = email, UserName = email, EmailConfirmed = true, DisplayName = name, DepartmentId = departmentId, CreatedAt = created };
            Require(await users.CreateAsync(user, password));
            Require(await users.AddToRolesAsync(user, roles));
            return user;
        }
    }

    private async Task AddBudgetsAsync(int year, CancellationToken ct)
    {
        var index = await DemoIndex.LoadAsync(db, ct);
        foreach (var y in new[] { year - 1, year })
        {
            var opened = new DateTimeOffset(y, 1, 1, 1, 0, 0, TimeSpan.Zero);
            foreach (var (department, category, amount) in new[] { ("IT", "ITEQ", 100_000m), ("IT", "SOFT", 60_000m), ("HR", "OFFC", 30_000m), ("HR", "FURN", 45_000m),
                         ("OPS", "WHSE", 180_000m), ("OPS", "SAFE", 40_000m) })
                await AsAsync("admin" + Mail, opened, s => s.GetRequiredService<BudgetService>().CreateAsync(
                    new SaveBudgetRequest(y, index.Departments[department], index.Categories[category], amount, $"Approved allocation for {y}", null), ct));
        }
    }

    private async Task DeliverNotificationsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchAsync(ct) > 0) { }
        var recent = now.AddDays(-7);
        await db.Notifications.Where(n => n.CreatedAt < recent && n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, n => n.CreatedAt.AddHours(3)), ct);
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}

/// <summary>Ids of the seeded master data by code.</summary>
internal sealed record DemoIndex(
    Dictionary<string, Guid> Departments, Dictionary<string, Guid> CostCentres, Dictionary<string, Guid> Categories, Dictionary<string, Guid> Units, Dictionary<string, Guid> Suppliers)
{
    public static async Task<DemoIndex> LoadAsync(AppDbContext db, CancellationToken ct) => new(
        await db.Departments.ToDictionaryAsync(d => d.Code, d => d.Id, ct), await db.CostCentres.ToDictionaryAsync(d => d.Code, d => d.Id, ct),
        await db.Categories.ToDictionaryAsync(d => d.Code, d => d.Id, ct), await db.Units.ToDictionaryAsync(d => d.Code, d => d.Id, ct),
        await db.Suppliers.ToDictionaryAsync(d => d.Code, d => d.Id, ct));
}
