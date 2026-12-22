using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Application.Approvals;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Invoicing;
using ProcureFlow.Application.Purchasing;
using ProcureFlow.Application.Receiving;
using ProcureFlow.Application.Requisitions;
using ProcureFlow.Application.Sourcing;
using ProcureFlow.Domain.Approvals;

namespace ProcureFlow.Infrastructure.Seeding;

internal sealed record DemoItem(string Description, string Specification, decimal Quantity, string Unit, decimal Estimate, decimal TaxRate = 0);
internal sealed record DemoQuote(string Supplier, decimal PriceFactor, int DeliveryDays, int WarrantyMonths, int PaymentDays, decimal Shipping = 0);
internal sealed record DemoNeed(string Department, string CostCentre, string Category, string Title, string Justification, DemoItem[] Items);

/// <summary>The demo purchases, from finished orders to requests still waiting for someone.</summary>
internal sealed class DemoStories(DemoSeeder seeder, DemoIndex index, DateTimeOffset now, int year)
{
    private static readonly DemoQuote[] Warehouse = [new("TITAN", 0.96m, 10, 24, 30, 180), new("SELAMAT", 1.01m, 7, 12, 30, 90)];
    private static readonly DemoQuote[] Office = [new("PERDANA", 0.97m, 5, 12, 30, 40), new("RUANGKERJA", 0.99m, 12, 24, 45, 60)];
    private static readonly DemoQuote[] Software = [new("TECHNOVA", 0.98m, 2, 12, 30), new("BYTEBRIDGE", 1.02m, 1, 12, 14), new("KLCOMPUTING", 1.00m, 3, 12, 30)];

    private readonly DemoTimeline _timeline = new();

    public Task RunAsync() => _timeline.RunAsync([LaptopsAsync, .. FinishedPurchases(), ExceptionAsync, .. InProgress()]);

    /// <summary>The acceptance scenario. It is the only activity on the IT equipment budget.</summary>
    private async Task LaptopsAsync()
    {
        var need = new DemoNeed("IT", "IT-100", "ITEQ", "Laptops for the support team",
            "Ten support laptops are five years old and past their warranty. Replacing them avoids repair costs and lost time.",
            [new("Business laptop, 14 inch", "Core Ultra 5, 16 GB RAM, 512 GB SSD, Windows 11 Pro", 10, "EA", 3_000m)]);
        // Early in January the story is compressed so it still lands in the current budget year.
        var yearStart = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.FromHours(8)).AddMinutes(1);
        var start = now.AddDays(-26) > yearStart ? now.AddDays(-26) : yearStart;
        var story = Story(need, start, Math.Min(1, (now - start) / TimeSpan.FromDays(21)));
        await story.ApproveAsync();
        await story.SourceAsync([new("TECHNOVA", 2_950m / 3_000m, 14, 24, 30), new("BYTEBRIDGE", 2_850m / 3_000m, 10, 36, 30), new("KLCOMPUTING", 1m, 7, 24, 14)]);
        await story.AwardAsync("BYTEBRIDGE", "Lowest total, longest warranty and delivery inside the required date.");
        await story.OrderAsync();
        await story.ReceiveAsync([6]);
        await story.ReceiveAsync([4]);
        await story.InvoiceAsync("BB-2041");
        await story.ApprovePaymentAsync();
        await story.PayAsync();
        await story.CloseAsync();
    }

    private IEnumerable<Func<Task>> FinishedPurchases() =>
    [
        () => FinishAsync(168, "TITAN", Warehouse, "TMH-1187", new("OPS", "OPS-100", "WHSE", "Pallet racking for bay C", "Bay C has no upright storage and stock is stacked on the floor.",
            [new("Pallet racking bay, 3 levels", "2.7 m wide, 1,000 kg per level", 12, "SET", 2_950m), new("Column guard", "Steel, yellow", 24, "EA", 85m)])),
        () => FinishAsync(141, "RUANGKERJA", Office, "RK-0932", new("HR", "HR-200", "FURN", "Ergonomic chairs for the open office", "Staff survey and the safety audit both flagged the current chairs.",
            [new("Task chair with lumbar support", "Adjustable arms, mesh back", 24, "EA", 620m)])),
        () => FinishAsync(112, "SELAMAT", Warehouse, "SIS-4410", new("OPS", "OPS-200", "SAFE", "Safety boots and vests", "Annual replacement for the warehouse and yard teams.",
            [new("Safety boots", "Steel toe, sizes 6 to 11", 45, "PAIR", 165m), new("High visibility vest", "Class 2", 60, "EA", 28m)])),
        () => FinishAsync(83, "TECHNOVA", Software, "TN-7705", new("IT", "IT-200", "SOFT", "Endpoint protection renewal", "The current licences expire and cover every staff device.",
            [new("Endpoint protection licence", "12 months, per device", 140, "LIC", 98m, 8m)])),
        () => FinishAsync(64, "TITAN", Warehouse, "TMH-1243", new("OPS", "OPS-100", "WHSE", "Electric pallet jacks", "Two manual jacks are beyond repair and slow down loading.",
            [new("Electric pallet jack", "1.5 tonne, lithium battery", 3, "EA", 6_400m)])),
        () => FinishAsync(47, "PERDANA", Office, "POS-3021", new("HR", "HR-100", "OFFC", "Onboarding kits for the new intake", "Thirty people join next month.",
            [new("Onboarding kit", "Notebook, bottle, lanyard and bag", 30, "SET", 74m), new("A4 paper", "80 gsm, 5 reams", 20, "BOX", 62m)]))
    ];

    private async Task FinishAsync(int daysAgo, string winner, DemoQuote[] quotes, string invoiceNo, DemoNeed need)
    {
        var story = Story(need, now.AddDays(-daysAgo), 1);
        await story.ApproveAsync();
        await story.SourceAsync(quotes);
        await story.AwardAsync(winner, "Best weighted score with acceptable delivery and terms.");
        await story.OrderAsync();
        await story.ReceiveAsync(null);
        await story.InvoiceAsync(invoiceNo);
        await story.ApprovePaymentAsync();
        await story.PayAsync();
        await story.CloseAsync();
    }

    /// <summary>The supplier bills for goods that were rejected, so the three-way match stops the invoice.</summary>
    private async Task ExceptionAsync()
    {
        var story = Story(new("OPS", "OPS-100", "WHSE", "Barcode scanners for picking", "Pickers share four scanners between eleven people.",
            [new("Rugged barcode scanner", "2D imager, 12 hour battery", 20, "EA", 890m)]), now.AddDays(-15), 1);
        await story.ApproveAsync();
        await story.SourceAsync(Warehouse);
        await story.AwardAsync("SELAMAT", "Faster delivery matters more than the small price difference.");
        await story.OrderAsync();
        await story.ReceiveAsync([12], rejected: [2], "Cracked housings, returned with the driver.");
        await story.InvoiceAsync("SIS-4502", overbill: 2);
    }

    private IEnumerable<Func<Task>> InProgress() =>
    [
        async () =>
        {
            var story = Story(new("OPS", "OPS-100", "WHSE", "Stretch film dispensers", "Hand wrapping causes strain and wastes film.",
                [new("Semi-automatic film dispenser", "For 500 mm rolls", 4, "EA", 1_950m)]), now.AddDays(-14), 1);
            await story.ApproveAsync();
            await story.SourceAsync(Warehouse);
            await story.AwardAsync("TITAN", "Lowest total and a longer warranty.");
            await story.OrderAsync();
            await story.ReceiveAsync(null);
            await story.InvoiceAsync("TMH-1261");
        },
        async () =>
        {
            var story = Story(new("HR", "HR-200", "FURN", "Meeting pods for the second floor", "Teams have no quiet space for calls.",
                [new("Two person meeting pod", "Ventilated, with power and lighting", 2, "EA", 9_800m)]), now.AddDays(-17), 1);
            await story.ApproveAsync();
            await story.SourceAsync(Office);
            await story.AwardAsync("RUANGKERJA", "Better warranty and installation included.");
            await story.OrderAsync();
            await story.ReceiveAsync(null);
            await story.InvoiceAsync("RK-0977");
            await story.ApprovePaymentAsync();
            await story.PayAsync(share: 0.5m);
        },
        async () =>
        {
            var story = Story(new("OPS", "OPS-200", "SAFE", "Fire extinguisher replacement", "Units on the ground floor fail inspection in two months.",
                [new("ABC dry powder extinguisher", "9 kg, wall bracket included", 18, "EA", 210m)]), now.AddDays(-8), 1);
            await story.ApproveAsync();
            await story.SourceAsync(Warehouse);
            await story.AwardAsync("SELAMAT", "Certified installer and the shortest delivery.");
            await story.OrderAsync(acknowledge: false);
        },
        async () =>
        {
            var story = Story(new("IT", "IT-200", "SOFT", "Backup storage subscription", "Current storage reaches its limit next quarter.",
                [new("Cloud backup storage", "10 TB, 12 months", 1, "LIC", 11_500m, 8m)]), now.AddDays(-7), 1);
            await story.ApproveAsync();
            await story.SourceAsync(Software);
            await story.AwardAsync("TECHNOVA", "Lowest total with the same service level as the other offers.", approve: false);
        },
        async () =>
        {
            var story = Story(new("HR", "HR-200", "FURN", "Training room tables", "The training room seats twelve and sessions now need twenty.",
                [new("Folding training table", "1,400 x 600 mm, castors", 10, "EA", 480m)]), now.AddDays(-6), 1);
            await story.ApproveAsync();
            await story.SourceAsync(Office, onlyFirstQuote: true);
        },
        () => Story(new("OPS", "OPS-100", "WHSE", "Conveyor belt spares", "One worn belt stopped the line twice last month.",
            [new("Conveyor belt section", "3 m, 600 mm wide", 4, "EA", 1_480m)]), now.AddDays(-3), 1).ApproveAsync(finance: false),
        () => Story(new("IT", "IT-200", "SOFT", "Design software renewal", "Six designers use these seats every day.",
            [new("Design suite seat", "12 months, named user", 6, "LIC", 1_350m, 8m)]), now.AddDays(-2), 1).SubmitAsync(),
        () => Story(new("HR", "HR-200", "FURN", "Interview room furniture", "The second interview room is still empty.",
            [new("Round meeting table", "1,000 mm", 1, "EA", 780m), new("Visitor chair", "Fabric, stackable", 4, "EA", 260m)]), now.AddDays(-5), 1)
            .RefuseAsync(ApprovalDecisionKind.Return, "Please check whether the spare chairs on level 3 can be used first."),
        () => Story(new("HR", "HR-100", "OFFC", "Second coffee machine", "The pantry queue is long in the morning.",
            [new("Bean to cup coffee machine", "Commercial, 80 cups a day", 1, "EA", 7_900m)]), now.AddDays(-20), 1)
            .RefuseAsync(ApprovalDecisionKind.Reject, "Not a priority this year. The existing machine is under a service contract."),
        () => Story(new("IT", "IT-100", "ITEQ", "Webcams for meeting rooms", "Remote colleagues cannot see the room.",
            [new("Conference webcam", "4K, wide angle", 5, "EA", 540m)]), now.AddHours(-5), 1).CreateAsync()
    ];

    private DemoStory Story(DemoNeed need, DateTimeOffset start, double pace) => new(seeder, _timeline, index, need, start, now, pace);
}

/// <summary>Interleaves the stories so steps run one at a time in date order, as they would have in real life.</summary>
internal sealed class DemoTimeline
{
    private readonly PriorityQueue<TaskCompletionSource, DateTimeOffset> _waiting = new();
    private TaskCompletionSource _idle = new();

    public async Task RunAsync(IReadOnlyList<Func<Task>> stories)
    {
        var running = stories.Select(TrackAsync).ToList();
        while (_waiting.TryDequeue(out var turn, out _))
        {
            _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            turn.SetResult();
            await _idle.Task;
            if (running.Find(t => t.IsFaulted) is { } failed) await failed;
        }
        await Task.WhenAll(running);
    }

    public Task WaitUntilAsync(DateTimeOffset at)
    {
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting.Enqueue(turn, at);
        _idle.TrySetResult();
        return turn.Task;
    }

    private async Task TrackAsync(Func<Task> story)
    {
        try
        {
            await story();
        }
        finally
        {
            _idle.TrySetResult();
        }
    }
}

/// <summary>One purchase moving through the workflow, with its own calendar.</summary>
internal sealed class DemoStory(DemoSeeder seeder, DemoTimeline timeline, DemoIndex index, DemoNeed need, DateTimeOffset start, DateTimeOffset now, double pace)
{
    private DateTimeOffset _at = start;
    private RequisitionDto _requisition = null!;
    private RfqDto _rfq = null!;
    private OrderDto _order = null!;
    private InvoiceDto _invoice = null!;
    private string _winner = "";
    private int _deliveries;

    private string Requester => DemoSeeder.StaffEmail(need.Department == "IT" ? "employee" : $"employee.{need.Department.ToLowerInvariant()}");
    private string Manager => DemoSeeder.StaffEmail(need.Department == "IT" ? "manager" : $"manager.{need.Department.ToLowerInvariant()}");
    private string Winner => DemoSeeder.SupplierEmail(_winner);
    private static string Finance => DemoSeeder.StaffEmail("finance");
    private static string FinanceManager => DemoSeeder.StaffEmail("financemanager");
    private static string Procurement => DemoSeeder.StaffEmail("procurement");
    private static string Receiving => DemoSeeder.StaffEmail("receiving");

    public async Task CreateAsync() => _requisition = await Do<RequisitionService, RequisitionDto>(Requester, 0, s => s.CreateAsync(new SaveRequisitionRequest(
        need.Title, index.Departments[need.Department], index.CostCentres[need.CostCentre], index.Categories[need.Category], Today.AddDays(45), need.Justification,
        [.. need.Items.Select(i => new SaveRequisitionLine(i.Description, i.Specification, i.Quantity, index.Units[i.Unit], i.Estimate, i.TaxRate))], null), default));

    public async Task SubmitAsync()
    {
        await CreateAsync();
        _requisition = await Do<RequisitionService, RequisitionDto>(Requester, 2, s => s.SubmitAsync(_requisition.Id, new(_requisition.RowVersion), default));
    }

    public async Task ApproveAsync(bool finance = true)
    {
        await SubmitAsync();
        await DecideAsync(Manager, 20, _requisition.Id);
        if (finance) await DecideAsync(Finance, 26, _requisition.Id);
    }

    public async Task RefuseAsync(ApprovalDecisionKind kind, string reason)
    {
        await SubmitAsync();
        await DecideAsync(Manager, 22, _requisition.Id, kind, reason);
    }

    public async Task SourceAsync(DemoQuote[] quotes, bool onlyFirstQuote = false)
    {
        _rfq = await Do<RfqService, RfqDto>(Procurement, 5, s => s.CreateAsync(new(_requisition.Id), default));
        var deadline = onlyFirstQuote ? now.AddDays(5) : _at.AddDays(6 * pace);
        _rfq = await Do<RfqService, RfqDto>(Procurement, 1, s => s.UpdateAsync(_rfq.Id, new(need.Title, "Prices in MYR. Delivery to the receiving bay, unloading included.", deadline, null,
            [.. quotes.Select(q => index.Suppliers[q.Supplier])], _rfq.RowVersion), default));
        _rfq = await Do<RfqService, RfqDto>(Procurement, 1, s => s.PublishAsync(_rfq.Id, new(_rfq.RowVersion), default));
        foreach (var quote in onlyFirstQuote ? quotes.Take(1) : quotes)
            await Do<PortalService, PortalInvitation>(DemoSeeder.SupplierEmail(quote.Supplier), 22, s => s.SubmitQuoteAsync(_rfq.Id, new SubmitQuoteRequest(
                quote.Shipping, quote.DeliveryDays, quote.WarrantyMonths, quote.PaymentDays, Today.AddDays(60), "Prices hold for the validity period.",
                [.. _rfq.Lines.OrderBy(l => l.LineNo).Select((l, i) => new SubmitQuoteLine(l.Id, Math.Round(need.Items[i].Estimate * quote.PriceFactor, 2), need.Items[i].TaxRate))]), default));
        if (onlyFirstQuote) return;
        await ReloadRfqAsync();
        _rfq = await Do<RfqService, RfqDto>(Procurement, 4, s => s.CloseAsync(_rfq.Id, new(_rfq.RowVersion, "All invited suppliers have responded."), default));
        await Do<RfqService, RfqComparison>(Procurement, 2, s => s.EvaluateAsync(_rfq.Id, new(null, _rfq.RowVersion), default));
        await ReloadRfqAsync();
    }

    public async Task AwardAsync(string winner, string reason, bool approve = true)
    {
        _winner = winner;
        var comparison = await Do<RfqService, RfqComparison>(Procurement, 0, s => s.CompareAsync(_rfq.Id, default));
        var quotation = comparison.Quotes.Single(q => q.SupplierId == index.Suppliers[winner]);
        _rfq = await Do<RfqService, RfqDto>(Procurement, 1, s => s.AwardAsync(_rfq.Id, new(quotation.QuotationId, reason, _rfq.RowVersion), default));
        if (approve) await DecideAsync(Manager, 18, _rfq.Awards.Single().Id);
    }

    public async Task OrderAsync(bool acknowledge = true)
    {
        _order = await Do<PurchaseOrderService, OrderDto>(Procurement, 4, s => s.CreateAsync(new(_rfq.Id, "ProcureFlow Sdn Bhd, Lot 6, Jalan Pelabur 23/1, 40300 Shah Alam, Selangor", null, null), default));
        _order = await Do<PurchaseOrderService, OrderDto>(Procurement, 1, s => s.SubmitAsync(_order.Id, new(_order.RowVersion), default));
        await DecideAsync(Finance, 20, _order.Id);
        await ReloadOrderAsync();
        _order = await Do<PurchaseOrderService, OrderDto>(Procurement, 3, s => s.IssueAsync(_order.Id, new(_order.RowVersion), default));
        if (acknowledge) await Do<PurchaseOrderService, OrderDto>(Winner, 18, s => s.AcknowledgeAsync(_order.Id, new(_order.RowVersion), default));
        await ReloadOrderAsync();
    }

    /// <summary>Accepts the given quantities per line, or everything still outstanding.</summary>
    public async Task ReceiveAsync(decimal[]? accepted, decimal[]? rejected = null, string? rejectionReason = null)
    {
        var lines = _order.Current.Lines.OrderBy(l => l.LineNo).Select((l, i) =>
            new SaveReceiptLine(l.LineNo, accepted?[i] ?? l.Quantity - l.Accepted, rejected?[i] ?? 0, rejectionReason)).ToList();
        var note = $"DN-{_order.Reference[^4..]}-{++_deliveries}";
        var receipt = await Do<GoodsReceiptService, ReceiptDto>(Receiving, 96, s => s.CreateAsync(new(_order.Id, Today, note, null, lines, null), default));
        await Do<GoodsReceiptService, ReceiptDto>(Receiving, 1, s => s.PostAsync(receipt.Id, new(receipt.RowVersion), default));
        await ReloadOrderAsync();
    }

    public async Task InvoiceAsync(string number, decimal overbill = 0)
    {
        var bill = await Do<InvoiceService, BillingProposal>(Winner, 24, s => s.ProposeAsync(_order.Id, default));
        _invoice = await Do<InvoiceService, InvoiceDto>(Winner, 1, s => s.CreateAsync(new(_order.Id, number, Today, bill.ShippingRemaining, bill.RoundingAdjustment,
            [.. bill.Lines.Select(l => new SaveInvoiceLine(l.LineNo, l.Billable + overbill, l.UnitPrice, l.TaxRate))], null), default));
        await Do<InvoiceService, InvoiceDto>(Winner, 1, s => s.SubmitAsync(_invoice.Id, new(_invoice.RowVersion), default));
    }

    public Task ApprovePaymentAsync() => DecideAsync(FinanceManager, 26, _invoice.Id);

    public async Task PayAsync(decimal share = 1)
    {
        _invoice = await Do<InvoiceService, InvoiceDto>(Finance, 22, s => s.GetAsync(_invoice.Id, default));
        await Do<InvoiceService, InvoiceDto>(Finance, 0, s => s.RecordPaymentAsync(_invoice.Id, new(Math.Round(_invoice.OutstandingAmount * share, 2), Today, "Bank transfer",
            $"TRX-{_invoice.Reference[^6..]}", null, _invoice.RowVersion), default));
    }

    public async Task CloseAsync()
    {
        await ReloadOrderAsync();
        await Do<PurchaseOrderService, OrderDto>(Procurement, 6, s => s.CloseAsync(_order.Id, new(false, null, _order.RowVersion), default));
    }

    private DateOnly Today => DateOnly.FromDateTime(_at.ToOffset(TimeSpan.FromHours(8)).DateTime);
    private async Task ReloadRfqAsync() => _rfq = await Do<RfqService, RfqDto>(Procurement, 0, s => s.GetAsync(_rfq.Id, default));
    private async Task ReloadOrderAsync() => _order = await Do<PurchaseOrderService, OrderDto>(Procurement, 0, s => s.GetAsync(_order.Id, default));

    private async Task DecideAsync(string email, double hoursLater, Guid documentId, ApprovalDecisionKind kind = ApprovalDecisionKind.Approve, string? reason = null)
    {
        await Do<ApprovalService, ApprovalDetail>(email, hoursLater, async s =>
        {
            var item = (await s.InboxAsync(new ListQuery { PageSize = 100 }, null, default)).Items.Single(a => a.DocumentId == documentId);
            var approval = await s.GetAsync(item.Id, default);
            return await s.DecideAsync(approval.Id, kind, new(approval.RowVersion, reason), default);
        });
    }

    private async Task<TResult> Do<TService, TResult>(string email, double hoursLater, Func<TService, Task<TResult>> step) where TService : notnull
    {
        _at = _at.AddHours(hoursLater * pace).AddSeconds(1);
        // Later steps of a recent story may never land in the future.
        if (_at > now) _at = now;
        await timeline.WaitUntilAsync(_at);
        return await seeder.AsAsync(email, _at, services => step(services.GetRequiredService<TService>()));
    }
}
