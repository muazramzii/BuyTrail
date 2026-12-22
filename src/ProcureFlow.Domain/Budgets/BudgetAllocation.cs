using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.MasterData;

namespace ProcureFlow.Domain.Budgets;

public enum BudgetLedgerType
{
    AllocationChanged,
    Reserved,
    ReservationReleased,
    Committed,
    CommitmentIncreased,
    CommitmentReleased,
    CommitmentReopened,
    Spent
}

/// <summary>What caused a ledger movement.</summary>
public sealed record BudgetSource(
    string DocumentType, Guid DocumentId, string DocumentReference,
    Guid ActorId, DateTimeOffset At, string CorrelationId, string? Note = null);

public sealed class BudgetAllocation : Aggregate
{
    private readonly List<BudgetLedgerEntry> _ledger = [];

    private BudgetAllocation() { }

    public BudgetAllocation(int fiscalYear, Guid departmentId, Guid categoryId)
    {
        FiscalYear = fiscalYear;
        DepartmentId = departmentId;
        CategoryId = categoryId;
    }

    public int FiscalYear { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public Guid CategoryId { get; private set; }
    public Category? Category { get; private set; }
    public decimal Allocated { get; private set; }
    public decimal Reserved { get; private set; }
    public decimal Committed { get; private set; }
    public decimal Spent { get; private set; }
    public decimal Available => Allocated - Reserved - Committed - Spent;
    public IReadOnlyCollection<BudgetLedgerEntry> Ledger => _ledger;

    public void SetAllocation(decimal amount, BudgetSource source)
    {
        var target = Money.Round(amount);
        if (target < 0) throw Fail.Validation("allocated", "Allocation cannot be negative.");
        if (target < Reserved + Committed + Spent)
            throw Fail.Rule("budget.below_usage",
                $"Allocation cannot drop below the {Money.Format(Reserved + Committed + Spent)} already in use.");
        if (target == Allocated) return;
        Post(BudgetLedgerType.AllocationChanged, target - Allocated, 0, 0, 0, source);
    }

    public void Reserve(decimal amount, BudgetSource source)
    {
        RequirePositive(amount);
        RequireAvailable(amount);
        Post(BudgetLedgerType.Reserved, 0, amount, 0, 0, source);
    }

    public void ReleaseReservation(decimal amount, BudgetSource source)
    {
        if (amount == 0) return;
        RequirePositive(amount);
        Post(BudgetLedgerType.ReservationReleased, 0, -amount, 0, 0, source);
    }

    /// <summary>Turns a reservation into a commitment and frees whatever the order did not need.</summary>
    public void Commit(decimal reservation, decimal amount, BudgetSource source)
    {
        RequirePositive(amount);
        if (amount > reservation)
            throw Fail.Rule("budget.reservation_exceeded",
                $"The order total {Money.Format(amount)} exceeds the reserved {Money.Format(reservation)}. Budget reapproval is required.");
        Post(BudgetLedgerType.Committed, 0, -amount, amount, 0, source);
        ReleaseReservation(reservation - amount, source);
    }

    public void AdjustCommitment(decimal delta, BudgetSource source)
    {
        if (delta == 0) return;
        if (delta > 0)
        {
            RequireAvailable(delta);
            Post(BudgetLedgerType.CommitmentIncreased, 0, 0, delta, 0, source);
            return;
        }
        Post(BudgetLedgerType.CommitmentReleased, 0, 0, delta, 0, source);
    }

    /// <summary>Returns a cancelled order's commitment to a reservation so sourcing can restart.</summary>
    public void ReopenReservation(decimal amount, BudgetSource source)
    {
        RequirePositive(amount);
        Post(BudgetLedgerType.CommitmentReopened, 0, amount, -amount, 0, source);
    }

    public void Spend(decimal amount, BudgetSource source)
    {
        RequirePositive(amount);
        if (amount > Committed)
            throw Fail.Rule("budget.commitment_exceeded", "Payment exceeds the committed budget.");
        Post(BudgetLedgerType.Spent, 0, 0, -amount, amount, source);
    }

    private void Post(BudgetLedgerType type, decimal allocated, decimal reserved, decimal committed, decimal spent, BudgetSource source)
    {
        var (a, r, c, s) = (Allocated + allocated, Reserved + reserved, Committed + committed, Spent + spent);
        if (a < 0 || r < 0 || c < 0 || s < 0 || a - r - c - s < 0)
            throw Fail.Rule("budget.negative_balance", "This movement would leave a negative budget balance.");
        (Allocated, Reserved, Committed, Spent) = (a, r, c, s);
        _ledger.Add(new BudgetLedgerEntry(Id, type, allocated, reserved, committed, spent, Available, source));
    }

    private void RequireAvailable(decimal amount)
    {
        if (amount > Available)
            throw Fail.Rule("budget.insufficient",
                $"Insufficient budget: {Money.Format(amount)} needed, {Money.Format(Available)} available.");
    }

    private static void RequirePositive(decimal amount)
    {
        if (amount <= 0) throw Fail.Rule("budget.invalid_amount", "Budget movements must be greater than zero.");
    }
}

public sealed class BudgetLedgerEntry : Entity, IAppendOnly
{
    private BudgetLedgerEntry() { }

    internal BudgetLedgerEntry(Guid allocationId, BudgetLedgerType type, decimal allocated, decimal reserved,
        decimal committed, decimal spent, decimal availableAfter, BudgetSource source)
    {
        BudgetAllocationId = allocationId;
        Type = type;
        AllocatedDelta = allocated;
        ReservedDelta = reserved;
        CommittedDelta = committed;
        SpentDelta = spent;
        AvailableAfter = availableAfter;
        DocumentType = source.DocumentType;
        DocumentId = source.DocumentId;
        DocumentReference = source.DocumentReference;
        ActorId = source.ActorId;
        OccurredAt = source.At;
        CorrelationId = source.CorrelationId;
        Note = source.Note;
    }

    public long Sequence { get; private set; }
    public Guid BudgetAllocationId { get; private set; }
    public BudgetLedgerType Type { get; private set; }
    public decimal AllocatedDelta { get; private set; }
    public decimal ReservedDelta { get; private set; }
    public decimal CommittedDelta { get; private set; }
    public decimal SpentDelta { get; private set; }
    public decimal AvailableAfter { get; private set; }
    public string DocumentType { get; private set; } = "";
    public Guid DocumentId { get; private set; }
    public string DocumentReference { get; private set; } = "";
    public Guid ActorId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string CorrelationId { get; private set; } = "";
    public string? Note { get; private set; }
}
