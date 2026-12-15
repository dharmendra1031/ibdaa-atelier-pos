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

        // Existing embedded monogram is the default for old installations or missing custom logo.
        if(data.Header.Rows.Count==1&&data.Header.Rows[0].IsNull("Logo"))
        {
            var defaultReport=System.Xml.Linq.XDocument.Load(Path.Combine(contentRoot,"Reports","Invoice80mm.rdlc"));
            var ns=defaultReport.Root!.Name.Namespace;
            var embedded=defaultReport.Descendants(ns+"EmbeddedImage").Single(x=>(string?)x.Attribute("Name")=="ClientMonogram");
            data.Header.Rows[0]["Logo"]=Convert.FromBase64String(embedded.Element(ns+"ImageData")!.Value);
            data.Header.Rows[0]["LogoMime"]=embedded.Element(ns+"MIMEType")!.Value;
        }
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
