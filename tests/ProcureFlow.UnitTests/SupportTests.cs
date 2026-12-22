using System.Text;
using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Application.Reporting;
using ProcureFlow.Domain.Security;

namespace ProcureFlow.UnitTests;

public sealed class SupportTests
{
    private sealed record Row(string Name, decimal Amount, Guid Id);

    [Fact]
    public void Csv_quotes_text_and_disarms_formulas()
    {
        var text = Encoding.UTF8.GetString(Csv.Write([new Row("=HYPERLINK(1)", -5.5m, Guid.NewGuid()), new Row("Lim, \"Dan\"", 1m, Guid.NewGuid())]));
        Assert.Equal("Name,Amount\r\n'=HYPERLINK(1),-5.5\r\n\"Lim, \"\"Dan\"\"\",1\r\n", text.TrimStart('\uFEFF').ReplaceLineEndings("\r\n"));
    }

    [Fact]
    public void Duties_that_must_stay_apart_never_share_a_role()
    {
        foreach (var role in Roles.All)
        {
            var can = Permissions.For([role]);
            Assert.False(can.Contains(Permissions.PaymentsRecord) && role == Roles.FinanceManager);
            Assert.False(can.Contains(Permissions.OrdersManage) && can.Contains(Permissions.ApprovalsDecide));
            Assert.False(can.Contains(Permissions.InvoicesSubmit) && can.Contains(Permissions.InvoicesReview));
        }
        Assert.DoesNotContain(Permissions.ApprovalsDecide, Permissions.For([Roles.Admin]));
        Assert.All(Permissions.For([Roles.Auditor]), p => Assert.True(p.EndsWith(".view") || p == Permissions.SignedIn));
        Assert.Equal([Permissions.SignedIn], Permissions.For([]));
    }

    [Fact]
    public void Business_dates_follow_kuala_lumpur()
    {
        Assert.Equal(new DateOnly(2026, 1, 1), new DateTimeOffset(2025, 12, 31, 16, 0, 0, TimeSpan.Zero).ToBusinessDate());
        Assert.Equal(new DateTimeOffset(2025, 12, 31, 16, 0, 0, TimeSpan.Zero), new DateOnly(2026, 1, 1).StartOfDayUtc());
    }

    [Fact]
    public void Role_labels_read_naturally() => Assert.Equal("Finance manager", Roles.Label(Roles.FinanceManager));
}
