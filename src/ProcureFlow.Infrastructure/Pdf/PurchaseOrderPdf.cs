using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;
using ProcureFlow.Application.Purchasing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ProcureFlow.Infrastructure.Pdf;

public static class PurchaseOrderPdf
{
    private const string Ink = "#182033";
    private const string Muted = "#667085";
    private const string Accent = "#4F46E5";
    private const string Line = "#E3E7EF";

    static PurchaseOrderPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Render(OrderDto order, OrderVersionDto version, string companyName)
    {
        var draft = version.IssuedAt is null;
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(Ink));
            page.Header().PaddingBottom(16).Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(companyName).FontSize(13).SemiBold();
                    c.Item().Text($"{order.DepartmentName} Department").FontColor(Muted);
                });
                row.ConstantItem(220).AlignRight().Column(c =>
                {
                    c.Item().AlignRight().Text(draft ? "PURCHASE ORDER (DRAFT)" : "PURCHASE ORDER").FontSize(13).SemiBold().FontColor(Accent);
                    c.Item().AlignRight().Text(order.Reference).FontSize(11).SemiBold();
                    c.Item().AlignRight().Text($"Version {version.VersionNo}").FontColor(Muted);
                });
            });
            page.Content().Column(c =>
            {
                c.Spacing(14);
                c.Item().Row(row =>
                {
                    row.RelativeItem().Column(s =>
                    {
                        s.Item().Text("Supplier").FontColor(Muted);
                        s.Item().Text(version.SupplierName).SemiBold();
                        s.Item().Text($"Reg. no. {version.SupplierRegistrationNo}");
                        s.Item().Text(version.SupplierAddress);
                        s.Item().Text($"{version.SupplierContact}, {version.SupplierEmail}, {version.SupplierPhone}");
                    });
                    row.ConstantItem(24);
                    row.RelativeItem().Column(s =>
                    {
                        s.Item().Text("Deliver to").FontColor(Muted);
                        s.Item().Text(version.DeliveryAddress).SemiBold();
                        s.Item().Text($"Expected {version.ExpectedDeliveryDate:d MMM yyyy}");
                        s.Item().Text($"Payment terms {version.PaymentTermDays} days, warranty {version.WarrantyMonths} months");
                        s.Item().Text(draft ? "Not issued" : $"Issued {version.IssuedAt!.Value.ToBusinessDate():d MMM yyyy}");
                    });
                });
                c.Item().Table(table =>
                {
                    table.ColumnsDefinition(d =>
                    {
                        d.ConstantColumn(24);
                        d.RelativeColumn(4);
                        d.RelativeColumn(1.2f);
                        d.RelativeColumn(1.6f);
                        d.RelativeColumn(0.9f);
                        d.RelativeColumn(1.8f);
                    });
                    table.Header(h =>
                    {
                        foreach (var (text, right) in new[] { ("#", false), ("Item", false), ("Quantity", true), ("Unit price", true), ("Tax", true), ("Amount (RM)", true) })
                        {
                            var cell = h.Cell().BorderBottom(1).BorderColor(Ink).PaddingVertical(5).PaddingHorizontal(3);
                            (right ? cell.AlignRight() : cell).Text(text).SemiBold();
                        }
                    });
                    foreach (var l in version.Lines)
                    {
                        Cell().Text($"{l.LineNo}");
                        Cell().Column(i =>
                        {
                            i.Item().Text(l.Description);
                            if (l.Specification is not null) i.Item().Text(l.Specification).FontColor(Muted).FontSize(8);
                        });
                        Cell().AlignRight().Text($"{l.Quantity:0.####} {l.UnitCode}");
                        Cell().AlignRight().Text($"{l.UnitPrice:N2}");
                        Cell().AlignRight().Text($"{l.TaxRate:0.##}%");
                        Cell().AlignRight().Text($"{l.NetAmount:N2}");
                    }
                    IContainer Cell() => table.Cell().BorderBottom(1).BorderColor(Line).PaddingVertical(5).PaddingHorizontal(3);
                });
                c.Item().AlignRight().Width(220).Column(t =>
                {
                    Total(t, "Subtotal", version.Subtotal, false);
                    Total(t, "Tax", version.TaxTotal, false);
                    Total(t, "Shipping", version.ShippingAmount, false);
                    t.Item().PaddingVertical(4).LineHorizontal(1).LineColor(Ink);
                    Total(t, "Total (MYR)", version.Total, true);
                });
                if (version.ChangeReason is not null) Block(c, "Reason for this version", version.ChangeReason);
                if (version.Terms.Length > 0) Block(c, "Terms", version.Terms);
            });
            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"{order.Reference} is valid only when issued through ProcureFlow.").FontColor(Muted).FontSize(8);
                row.ConstantItem(80).AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontColor(Muted).FontSize(8));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static void Block(ColumnDescriptor c, string label, string text) => c.Item().Column(s =>
    {
        s.Item().Text(label).FontColor(Muted);
        s.Item().Text(text);
    });

    private static void Total(ColumnDescriptor c, string label, decimal value, bool strong) => c.Item().Row(r =>
    {
        var left = r.RelativeItem().Text(label);
        var right = r.RelativeItem().AlignRight().Text($"{value:N2}");
        if (!strong) return;
        left.SemiBold().FontSize(11);
        right.SemiBold().FontSize(11);
    });
}
