using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;
using ProcureFlow.Infrastructure.Seeding;

namespace ProcureFlow.IntegrationTests;

public sealed class DemoSeedTests
{
    [Fact]
    public async Task Demo_data_ends_with_the_expected_balances_and_open_work()
    {
        using var host = TestHost.Isolated();
        try
        {
            await host.InScopeAsync(async s => { await s.GetRequiredService<DemoSeeder>().SeedAsync(host.DataPath, default); return 0; });
            var events = await host.DbAsync(db => db.AuditEvents.CountAsync());
            await host.InScopeAsync(async s => { await s.GetRequiredService<DemoSeeder>().SeedAsync(host.DataPath, default); return 0; });
            Assert.Equal(events, await host.DbAsync(db => db.AuditEvents.CountAsync()));

            var budgets = await host.DbAsync(db => db.BudgetAllocations.AsNoTracking().Include(b => b.Ledger).Include(b => b.Department).Include(b => b.Category).ToListAsync());
            Assert.All(budgets, b => Assert.Equal((b.Allocated, b.Reserved, b.Committed, b.Spent),
                (b.Ledger.Sum(l => l.AllocatedDelta), b.Ledger.Sum(l => l.ReservedDelta), b.Ledger.Sum(l => l.CommittedDelta), b.Ledger.Sum(l => l.SpentDelta))));
            var it = budgets.Single(b => b.FiscalYear == World.Today.Year && b.Department!.Code == "IT" && b.Category!.Code == "ITEQ");
            Assert.Equal((71_500m, 0m, 0m, 28_500m), (it.Available, it.Reserved, it.Committed, it.Spent));

            var laptops = await host.DbAsync(db => db.PurchaseOrders.SingleAsync(o => o.Title == "Laptops for the support team"));
            Assert.Equal(PurchaseOrderStatus.Closed, laptops.Status);
            Assert.Equal([28_500m, 29_500m, 30_000m], await host.DbAsync(db => db.Quotations.Where(q => q.RfqId == laptops.RfqId).SelectMany(q => q.Versions).Select(v => v.Total).OrderBy(t => t).ToListAsync()));
            Assert.Equal(1, await host.DbAsync(db => db.Invoices.CountAsync(i => i.Status == InvoiceStatus.Exception)));
            Assert.Equal(1, await host.DbAsync(db => db.Rfqs.CountAsync(r => r.Status == RfqStatus.Open)));
            foreach (var status in new[] { RequisitionStatus.Draft, RequisitionStatus.PendingManager, RequisitionStatus.PendingFinance, RequisitionStatus.RevisionRequired, RequisitionStatus.Rejected })
                Assert.True(await host.DbAsync(db => db.Requisitions.AnyAsync(r => r.Status == status)), $"No {status} request was seeded.");
            Assert.True(await host.DbAsync(db => db.AuditEvents.AllAsync(a => a.OccurredAt <= DateTimeOffset.UtcNow)));
        }
        finally
        {
            host.DropDatabase();
        }
    }
}
