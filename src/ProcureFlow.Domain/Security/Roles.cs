namespace ProcureFlow.Domain.Security;

public static class Roles
{
    public const string Employee = "Employee";
    public const string DepartmentManager = "DepartmentManager";
    public const string FinanceOfficer = "FinanceOfficer";
    public const string ProcurementOfficer = "ProcurementOfficer";
    public const string Supplier = "Supplier";
    public const string ReceivingOfficer = "ReceivingOfficer";
    public const string FinanceManager = "FinanceManager";
    public const string Auditor = "Auditor";
    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> All =
    [
        Employee, DepartmentManager, FinanceOfficer, ProcurementOfficer, Supplier,
        ReceivingOfficer, FinanceManager, Auditor, Admin
    ];

    /// <summary>Role name as shown to people, for example "Finance officer".</summary>
    public static string Label(string role) => string.Concat(role.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {char.ToLowerInvariant(c)}" : c.ToString()));
}
