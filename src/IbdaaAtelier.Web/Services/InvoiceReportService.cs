using IbdaaAtelier.Web.Reports.DataSets;
using Microsoft.Reporting.NETCore;

namespace IbdaaAtelier.Web.Services;

public static class InvoiceReportService
{
    public static byte[] RenderPdf(InvoiceDataSet data,string paper,string contentRoot)
    {
        var reportName = paper switch
        {
            "a4" => "InvoiceA4.rdlc",
            "80mm" => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
                ? "Invoice80mmAr.rdlc" : "Invoice80mm.rdlc",
            _ => throw new ArgumentException("Unknown paper size.", nameof(paper))
        };

        var file = Path.Combine(contentRoot, "Reports", reportName);
        using var definition = File.OpenRead(file);
        using var report = new LocalReport();
        report.LoadReportDefinition(definition);
        report.DataSources.Add(new ReportDataSource("InvoiceHeader", data.Header));
        report.DataSources.Add(new ReportDataSource("InvoiceLines", data.Lines));
        report.DataSources.Add(new ReportDataSource("InvoicePayments", data.Payments));
        return report.Render("PDF");
    }
}
