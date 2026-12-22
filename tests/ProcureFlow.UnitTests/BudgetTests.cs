using ProcureFlow.Domain.Budgets;
using ProcureFlow.Domain.Common;

namespace ProcureFlow.UnitTests;

public sealed class BudgetTests
{
    private static readonly BudgetSource Source = new("Test", Guid.NewGuid(), "T-1", Guid.NewGuid(), Documents.Now, "c");

    private static BudgetAllocation Allocation(decimal amount)
    {
        var allocation = new BudgetAllocation(2026, Guid.NewGuid(), Guid.NewGuid());
        allocation.SetAllocation(amount, Source);
        return allocation;
    }

    [Fact]
    public void The_acceptance_scenario_moves_money_through_every_bucket()
    {
        var b = Allocation(100_000m);
        b.Reserve(30_000m, Source);
        b.Commit(30_000m, 28_500m, Source);
        Assert.Equal((71_500m, 0m, 28_500m, 0m), (b.Available, b.Reserved, b.Committed, b.Spent));
        b.Spend(10_000m, Source);
        b.Spend(18_500m, Source);
        Assert.Equal((71_500m, 0m, 0m, 28_500m), (b.Available, b.Reserved, b.Committed, b.Spent));
        Assert.Equal(b.Available, b.Ledger.Sum(l => l.AllocatedDelta - l.ReservedDelta - l.CommittedDelta - l.SpentDelta));
        Assert.Equal(b.Available, b.Ledger.Last().AvailableAfter);
    }

    [Theory]
    [InlineData(100.01)]
    [InlineData(0)]
    [InlineData(-5)]
    public void Reservations_need_a_positive_amount_within_the_available_balance(decimal amount) =>
        Assert.Throws<AppException>(() => Allocation(100m).Reserve(amount, Source));

    [Fact]
    public void Nothing_can_push_a_balance_below_zero()
    {
        var b = Allocation(100m);
        b.Reserve(60m, Source);
        Assert.Equal("budget.negative_balance", Assert.Throws<AppException>(() => b.ReleaseReservation(61m, Source)).Code);
        Assert.Equal("budget.reservation_exceeded", Assert.Throws<AppException>(() => b.Commit(60m, 60.01m, Source)).Code);
        Assert.Equal("budget.commitment_exceeded", Assert.Throws<AppException>(() => b.Spend(1m, Source)).Code);
        Assert.Equal("budget.below_usage", Assert.Throws<AppException>(() => b.SetAllocation(59m, Source)).Code);
        Assert.Equal((40m, 60m), (b.Available, b.Reserved));
    }

    [Fact]
    public void Money_rounds_half_away_from_zero_per_line()
    {
        Assert.Equal(1_000.01m, Money.LineNet(3, 333.335m));
        Assert.Equal(0.13m, Money.Tax(2.10m, 6m));
        Assert.Equal("RM 1,234.50", Money.Format(1234.5m));
    }
}
