using System.Data;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Reporting.NETCore;

namespace IbdaaAtelier.Web.Services;

public static class OperationalReportService
{
    public static byte[] RenderOrderFollowup(FreshOrderFollowupPage page,bool ar,string format,string contentRoot)
    {
        if(page.Truncated||format is not ("PDF" or "EXCELOPENXML"))throw new ArgumentException("Invalid report export.");
        var data=new DataTable();
        foreach(var col in new[]{"Invoice","Customer","Garment","Quantity","Channel","Tailor","Status","Due","Alert"})
            data.Columns.Add(col,col=="Quantity"?typeof(int):typeof(string));
        foreach(var row in page.Rows)
            data.Rows.Add(row.Invoice,ar?row.CustomerAr:row.Customer,ar?row.GarmentAr:row.Garment,row.Quantity,
                FreshOrderFollowupPage.ChannelLabel(row.Channel,ar),ar?row.TailorAr:row.Tailor,
                FreshOrderFollowupPage.StageLabel(row.Stage,ar),FreshOrderFollowupPage.DateText(row.Due),
                FreshOrderFollowupPage.AlertLabel(row.Alert,ar));
        var meta=new DataTable();
        meta.Columns.Add("Period",typeof(string));
        meta.Rows.Add($"{FreshOrderFollowupPage.DateText(page.From)} — {FreshOrderFollowupPage.DateText(page.To)} (Kuwait)");
        using var definition=File.OpenRead(Path.Combine(contentRoot,"Reports","OrderFollowup.rdlc"));
        using var report=new LocalReport();
        report.LoadReportDefinition(definition);
        report.DataSources.Add(new ReportDataSource("ReportRows",data));
        report.DataSources.Add(new ReportDataSource("ReportMeta",meta));
        return report.Render(format);
    }
}
