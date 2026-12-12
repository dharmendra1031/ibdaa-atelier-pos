using IbdaaAtelier.Web.Reports.DataSets;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Reporting.NETCore;

namespace IbdaaAtelier.Web.Services;

public static class OperationalReportService
{
    public static byte[] RenderOrderFollowup(FreshOrderFollowupPage page,bool ar,string format,string contentRoot)
    {
        if(page.Truncated||format is not ("PDF" or "EXCELOPENXML"))throw new ArgumentException("Invalid report export.");
        using var data=new OrderFollowupDataSet();
        foreach(var row in page.Rows)
            data.ReportRows.AddReportRowsRow(row.Invoice,ar?row.CustomerAr:row.Customer,ar?row.GarmentAr:row.Garment,row.Quantity,
                FreshOrderFollowupPage.ChannelLabel(row.Channel,ar),ar?row.TailorAr:row.Tailor,
                FreshOrderFollowupPage.StageLabel(row.Stage,ar),FreshOrderFollowupPage.DateText(row.Due),
                FreshOrderFollowupPage.AlertLabel(row.Alert,ar));
        data.ReportMeta.AddReportMetaRow($"{FreshOrderFollowupPage.DateText(page.From)} — {FreshOrderFollowupPage.DateText(page.To)} (Kuwait)");
        using var definition=File.OpenRead(Path.Combine(contentRoot,"Reports","OrderFollowup.rdlc"));
        using var report=new LocalReport();
        report.LoadReportDefinition(definition);
        report.DataSources.Add(new ReportDataSource("ReportRows",data.ReportRows));
        report.DataSources.Add(new ReportDataSource("ReportMeta",data.ReportMeta));
        return report.Render(format);
    }
}
