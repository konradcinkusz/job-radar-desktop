using System.Net;
using System.Text;

namespace Kariera.Orders;

public sealed record InvoiceLine(string Description, long NetGrosze, int VatRatePercent, long VatGrosze, long GrossGrosze);

/// <summary>
/// Placeholder invoice data built from a paid order. It is NOT a KSeF-compliant invoice: there is no seller or buyer tax data, no legal numbering,
/// no FA(3) structure and nothing is sent to KSeF. See docs/ORDERS.md and docs/HUMAN-TODO.md (invoicing).
/// </summary>
public sealed record InvoiceModel(string Number, DateOnly IssueDate, string OrderId, string BuyerLabel, IReadOnlyList<InvoiceLine> Lines, long NetGrosze, long VatGrosze, long GrossGrosze)
{
    public const string Notice = "NOT a KSeF-compliant invoice — placeholder";

    public static InvoiceModel From(OrderRecord o)
    {
        var date = DateOnly.FromDateTime((o.PaidAt ?? o.CreatedAt).UtcDateTime);
        var line = new InvoiceLine("Kariera yearly licence (digital content) with included AI credits", o.NetGrosze, o.VatRatePercent, o.VatGrosze, o.GrossGrosze);
        return new InvoiceModel($"PLACEHOLDER/{date:yyyy}/{o.Id[4..12]}", date, o.Id, o.EmailMasked, [line], o.NetGrosze, o.VatGrosze, o.GrossGrosze);
    }
}

/// <summary>Renders <see cref="InvoiceModel"/> as a self-contained HTML page. Every value is HTML-encoded and the placeholder notice is always on the page.</summary>
public static class InvoiceRenderer
{
    public static string Render(InvoiceModel m)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>").Append(E(m.Number)).Append("</title>")
          .Append("<style>body{font-family:sans-serif;margin:2rem;color:#111}.notice{border:3px solid #b00020;color:#b00020;padding:1rem;font-weight:bold;margin-bottom:1.5rem}")
          .Append("table{border-collapse:collapse;width:100%}td,th{border:1px solid #999;padding:.4rem;text-align:left}td.n,th.n{text-align:right}</style></head><body>");
        sb.Append("<div class=\"notice\" role=\"alert\">").Append(E(InvoiceModel.Notice)).Append("</div>");
        sb.Append("<h1>Invoice ").Append(E(m.Number)).Append("</h1>");
        sb.Append("<p>Issue date: ").Append(m.IssueDate.ToString("yyyy-MM-dd")).Append("<br>Order: ").Append(E(m.OrderId)).Append("<br>Buyer (masked): ").Append(E(m.BuyerLabel)).Append("</p>");
        sb.Append("<table><thead><tr><th>Description</th><th class=\"n\">Net</th><th class=\"n\">VAT rate</th><th class=\"n\">VAT</th><th class=\"n\">Gross</th></tr></thead><tbody>");
        foreach (var l in m.Lines)
            sb.Append("<tr><td>").Append(E(l.Description)).Append("</td><td class=\"n\">").Append(Pricing.Format(l.NetGrosze)).Append("</td><td class=\"n\">")
              .Append(l.VatRatePercent).Append("%</td><td class=\"n\">").Append(Pricing.Format(l.VatGrosze)).Append("</td><td class=\"n\">").Append(Pricing.Format(l.GrossGrosze)).Append("</td></tr>");
        sb.Append("</tbody><tfoot><tr><th>Total</th><th class=\"n\">").Append(Pricing.Format(m.NetGrosze)).Append("</th><th></th><th class=\"n\">").Append(Pricing.Format(m.VatGrosze))
          .Append("</th><th class=\"n\">").Append(Pricing.Format(m.GrossGrosze)).Append("</th></tr></tfoot></table>");
        sb.Append("<p>").Append(E(InvoiceModel.Notice)).Append(". No seller or buyer tax data; do not use for accounting.</p></body></html>");
        return sb.ToString();
    }
}
