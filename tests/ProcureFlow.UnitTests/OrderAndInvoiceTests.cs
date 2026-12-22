using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Invoicing;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Receiving;

namespace ProcureFlow.UnitTests;

public sealed class OrderAndInvoiceTests
{
    private static readonly DeliveryDetails Delivery = new("Bay 1", Documents.Today.AddDays(10), "");

    private static Invoice Bill(PurchaseOrder order, decimal quantity, decimal price, decimal tax = 0, decimal shipping = 0, decimal rounding = 0)
    {
        order.RefreshReceiptStatus(Documents.Progress(order.Current.Lines.First().Quantity), Documents.Now);
        var invoice = new Invoice("INV-1", order, "A-1", Documents.Today, shipping, rounding, [new InvoiceLineInput(1, quantity, price, tax)], Guid.NewGuid(), Documents.Now);
        invoice.Submit(Documents.Now);
        return invoice;
    }

    [Theory]
    [InlineData(10, 100, 0, 0, null)]
    [InlineData(11, 100, 0, 0, MatchCheck.Quantity)]
    [InlineData(10, 100.01, 0, 0, MatchCheck.UnitPrice)]
    [InlineData(10, 99, 0, 0, MatchCheck.UnitPrice)]
    [InlineData(10, 100, 6, 0, MatchCheck.TaxRate)]
    [InlineData(10, 100, 0, 1, MatchCheck.Shipping)]
    public void Matching_has_no_tolerance(decimal quantity, decimal price, decimal tax, decimal shipping, MatchCheck? failing)
    {
        var order = Documents.Order();
        var invoice = Bill(order, quantity, price, tax, shipping);
        var matched = invoice.Match(order, Documents.Progress(10), 0, 0, Documents.Now);
        Assert.Equal(failing is null, matched);
        if (failing is { } check) Assert.Contains(invoice.MatchResults, r => r.Check == check && !r.Passed);
        Assert.Equal(matched ? InvoiceStatus.Matched : InvoiceStatus.Exception, invoice.Status);
    }

    [Fact]
    public void Dates_in_the_future_are_judged_by_the_malaysian_calendar()
    {
        var order = Documents.Order();
        order.RefreshReceiptStatus(Documents.Progress(10), Documents.Now);
        var lateEvening = new DateTimeOffset(2026, 6, 1, 15, 59, 0, TimeSpan.Zero);
        Invoice DatedTomorrow(DateTimeOffset now) => new("INV-1", order, "A-1", Documents.Today.AddDays(1), 0, 0, [new InvoiceLineInput(1, 1, 100, 0)], Guid.NewGuid(), now);
        Assert.Throws<AppException>(() => DatedTomorrow(lateEvening));
        Assert.Equal(Documents.Today.AddDays(1), DatedTomorrow(lateEvening.AddMinutes(1)).InvoiceDate);
    }

    [Fact]
    public void Already_billed_quantities_are_taken_off_what_may_be_billed()
    {
        var order = Documents.Order();
        Assert.False(Bill(order, 5, 100).Match(order, Documents.Progress(accepted: 10, invoiced: 6), 600, 0, Documents.Now));
        Assert.True(Bill(order, 4, 100).Match(order, Documents.Progress(accepted: 10, invoiced: 6), 600, 0, Documents.Now));
    }

    [Fact]
    public void A_variance_within_the_commitment_can_be_accepted_but_overbilling_cannot()
    {
        var order = Documents.Order();
        var cheaper = Bill(order, 10, 99);
        cheaper.Match(order, Documents.Progress(10), 0, 0, Documents.Now);
        cheaper.AcceptVariance("Goodwill discount from supplier.", Guid.NewGuid(), Documents.Now);
        Assert.Equal(InvoiceStatus.Matched, cheaper.Status);

        var dearer = Bill(order, 10, 101);
        dearer.Match(order, Documents.Progress(10), 0, 0, Documents.Now);
        Assert.Equal("invoice.variance_blocked", Assert.Throws<AppException>(() => dearer.AcceptVariance("Agreed on the phone.", Guid.NewGuid(), Documents.Now)).Code);
    }

    [Fact]
    public void Payment_needs_approval_a_different_person_and_stays_within_the_invoice()
    {
        var order = Documents.Order();
        var invoice = Bill(order, 10, 100);
        var approver = Guid.NewGuid();
        var recorder = Guid.NewGuid();
        Payment Pay(decimal amount, Guid by) => invoice.RecordPayment("PAY-1", amount, Documents.Today, "Bank transfer", "TRX", null, by, Documents.Now);
        Assert.Throws<AppException>(() => Pay(1, recorder));
        invoice.Match(order, Documents.Progress(10), 0, 0, Documents.Now);
        invoice.RequestPaymentApproval(Documents.Now);
        invoice.ApprovePayment(approver, Documents.Now);
        Assert.Equal("payment.separation_of_duties", Assert.Throws<AppException>(() => Pay(1, approver)).Code);
        Pay(400, recorder);
        Assert.Equal((InvoiceStatus.PartiallyPaid, 600m), (invoice.Status, invoice.OutstandingAmount));
        Assert.Equal("payment.exceeds_outstanding", Assert.Throws<AppException>(() => Pay(600.01m, recorder)).Code);
        Assert.Throws<AppException>(() => Pay(0.001m, recorder));
        Pay(600, recorder);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
    }

    [Theory]
    [InlineData("INV-2026/001", "INV2026001")]
    [InlineData(" inv 2026 001 ", "INV2026001")]
    public void Invoice_numbers_ignore_case_and_punctuation(string input, string expected) => Assert.Equal(expected, Invoice.Normalize(input));

    [Fact]
    public void An_amendment_cannot_drop_below_what_was_accepted_or_reprice_invoiced_lines()
    {
        var order = Documents.Order();
        order.RefreshReceiptStatus(Documents.Progress(6), Documents.Now);
        void Amend(decimal quantity, decimal price, decimal invoiced) => order.Amend("Change the order.", Delivery, 0, [new AmendedLine(1, quantity, price)],
            Documents.Progress(6, invoiced), Documents.Officer, Documents.Now);
        Assert.Throws<AppException>(() => Amend(5, 100, 0));
        Assert.Throws<AppException>(() => Amend(10, 101, 3));
        Amend(8, 100, 3);
        Assert.Equal((10m, 8m), (order.Current.Lines.Single().Quantity, order.PendingAmendment!.Lines.Single().Quantity));
        Assert.Equal("po.amendment_open", Assert.Throws<AppException>(() => Amend(9, 100, 3)).Code);
        order.MarkApproved(2, Documents.Now);
        Assert.Equal(-200m, order.IssueAmendment(Documents.Progress(6, 3), Documents.Now));
        Assert.Equal((800m, 2), (order.OutstandingCommitment, order.CurrentVersionNo));
    }

    [Fact]
    public void Receipts_cannot_exceed_the_order_and_rejections_need_a_reason()
    {
        var order = Documents.Order();
        GoodsReceipt Receive(decimal accepted, decimal rejected = 0, string? reason = null) => new("GRN-1", order, Documents.Today, null, null,
            [new GoodsReceiptLineInput(1, accepted, rejected, reason)], Guid.NewGuid(), Documents.Now);
        Assert.Throws<AppException>(() => Receive(1, 1));
        Assert.Throws<AppException>(() => Receive(0));
        Assert.Equal("receipt.over_receipt", Assert.Throws<AppException>(() => Receive(5).Post(order, Documents.Progress(6), Guid.NewGuid(), Documents.Now)).Code);
        var posted = Receive(4, 2, "Damaged");
        posted.Post(order, Documents.Progress(6), Guid.NewGuid(), Documents.Now);
        Assert.Throws<AppException>(() => posted.Update(order, Documents.Today, null, null, [new GoodsReceiptLineInput(1, 1, 0, null)], Documents.Now));
        Assert.Equal("receipt.already_invoiced", Assert.Throws<AppException>(() => posted.Reverse("Counted wrongly.", Documents.Progress(10, 8), Guid.NewGuid(), Documents.Now)).Code);
    }
}
