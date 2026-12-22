using ProcureFlow.Domain.MasterData;
using ProcureFlow.Domain.Purchasing;
using ProcureFlow.Domain.Requisitions;
using ProcureFlow.Domain.Sourcing;

namespace ProcureFlow.UnitTests;

/// <summary>Builds documents the way the workflow does, without a database.</summary>
internal static class Documents
{
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 2, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 6, 1);
    public static readonly Guid Officer = Guid.NewGuid();

    public static Requisition Requisition(params (decimal Quantity, decimal Price, decimal Tax)[] lines) =>
        new("REQ-1", Guid.NewGuid(), new RequisitionHeader("Laptops", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Today.AddDays(30), "Replacement devices."),
            [.. lines.Select(l => new RequisitionLineInput("Item", null, l.Quantity, Guid.NewGuid(), l.Price, l.Tax))], Now);

    public static Requisition Approved(params (decimal Quantity, decimal Price, decimal Tax)[] lines)
    {
        var requisition = Requisition(lines);
        requisition.Submit(Guid.NewGuid(), "{}", Now);
        requisition.ForwardToFinance(Now);
        requisition.Approve(Now);
        return requisition;
    }

    public static Supplier Supplier(Guid categoryId)
    {
        var supplier = new Supplier { Code = "S", Name = "Supplier", RegistrationNo = "R", TaxNo = "T", ContactName = "C", Email = "s@example.test", Phone = "1", Address = "A" };
        supplier.SetCategories([categoryId]);
        return supplier;
    }

    public static (Rfq Rfq, Supplier[] Suppliers) OpenRfq(Requisition requisition, int suppliers = 1)
    {
        var rfq = new Rfq("RFQ-1", requisition, Officer, Now);
        var invited = Enumerable.Range(0, suppliers).Select(_ => Supplier(requisition.CategoryId)).ToArray();
        rfq.Update("Laptops", "", Now.AddDays(5), ScoringWeights.Default, invited, Now);
        rfq.Publish(Now);
        return (rfq, invited);
    }

    public static Quotation Quote(Rfq rfq, Supplier supplier, decimal price, decimal tax = 0, decimal shipping = 0, int days = 10, int warranty = 12, int terms = 30)
    {
        var quotation = new Quotation("QUO-1", rfq.Id, supplier.Id, Now);
        quotation.Submit(rfq, new QuotationOffer(shipping, days, warranty, terms, Today.AddDays(60), null,
            [.. rfq.Lines.Select(l => new QuotationLineInput(l.Id, price, tax))]), Guid.NewGuid(), Now);
        return quotation;
    }

    /// <summary>An issued one line order.</summary>
    public static PurchaseOrder Order(decimal quantity = 10, decimal price = 100, decimal tax = 0, decimal shipping = 0)
    {
        var requisition = Approved((quantity, price, tax));
        var (rfq, suppliers) = OpenRfq(requisition);
        var quotation = Quote(rfq, suppliers[0], price, tax, shipping);
        rfq.Close("Early", Now);
        rfq.Evaluate([quotation.CurrentVersion!], ScoringWeights.Default, Now);
        var award = new Award(rfq, quotation, quotation.CurrentVersion!, "Best offer overall.", Officer, Now);
        award.Approve(Now);
        var order = new PurchaseOrder("PO-1", award, rfq, quotation.CurrentVersion!, suppliers[0], Guid.NewGuid(), new DeliveryDetails("Bay 1", Today.AddDays(10), ""), Officer, Now);
        order.SubmitForApproval(Now);
        order.MarkApproved(1, Now);
        order.Issue(Now);
        return order;
    }

    public static LineProgress[] Progress(decimal accepted, decimal invoiced = 0) => [new LineProgress(1, accepted, 0, invoiced)];
}
