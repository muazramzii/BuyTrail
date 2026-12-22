using ProcureFlow.Domain.Common;

namespace ProcureFlow.Domain.MasterData;

public sealed class Department : Aggregate
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ManagerId { get; set; }

    /// <summary>Approves in place of the manager when the manager is the requester.</summary>
    public Guid? AlternateApproverId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CostCentre : Aggregate
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid DepartmentId { get; set; }
    public Department? Department { get; private set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Category : Aggregate
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class Unit : Aggregate
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class FiscalYear : Aggregate
{
    public int Year { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsOpen { get; set; } = true;

    public bool Contains(DateOnly date) => date >= StartDate && date <= EndDate;
}

public enum SupplierStatus { Active, Suspended }

public sealed class Supplier : Aggregate
{
    private readonly List<SupplierCategory> _categories = [];

    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string RegistrationNo { get; set; } = "";
    public string TaxNo { get; set; } = "";
    public string ContactName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public SupplierStatus Status { get; set; } = SupplierStatus.Active;
    public IReadOnlyCollection<SupplierCategory> Categories => _categories;

    public void SetCategories(IReadOnlyCollection<Guid> categoryIds)
    {
        _categories.RemoveAll(c => !categoryIds.Contains(c.CategoryId));
        foreach (var id in categoryIds.Where(id => _categories.All(c => c.CategoryId != id)).ToList())
            _categories.Add(new SupplierCategory { SupplierId = Id, CategoryId = id });
    }

    public bool Supplies(Guid categoryId) => _categories.Any(c => c.CategoryId == categoryId);
}

public sealed class SupplierCategory
{
    public Guid SupplierId { get; set; }
    public Guid CategoryId { get; set; }
}

/// <summary>Links a login to the one supplier it acts for.</summary>
public sealed class SupplierUser
{
    public Guid UserId { get; set; }
    public Guid SupplierId { get; set; }
    public Supplier? Supplier { get; private set; }
}

/// <summary>Departments a receiving officer is assigned to.</summary>
public sealed class ReceivingAssignment
{
    public Guid UserId { get; set; }
    public Guid DepartmentId { get; set; }
}
