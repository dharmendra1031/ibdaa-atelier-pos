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
    public static byte[] RenderJobProfitability(FreshJobProfitabilityPage page,bool ar,string format,string contentRoot)
    {
        if(page.Truncated||format is not ("PDF" or "EXCELOPENXML"))throw new ArgumentException("Invalid report export.");
        using var data=new JobProfitabilityDataSet();
        foreach(var row in page.Rows)
            data.ReportRows.AddReportRowsRow(row.Invoice+" / "+row.Id,ar?row.ProductAr:row.Product,
                FreshJobProfitabilityPage.KindLabel(row.Kind,ar),ar?row.TailorAr:row.Tailor,
                row.Costs.Revenue,row.Costs.MaterialCost,row.Costs.LabourCost,row.Costs.RecordedDirectBalance,
                FreshJobProfitabilityPage.StatusLabel(row.Costs,ar));
        string Money(decimal v)=>v.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture);
        var period=$"{FreshOrderFollowupPage.DateText(page.From)} — {FreshOrderFollowupPage.DateText(page.To)} (Kuwait)";
        var summary=ar?$"إجمالي البنود {Money(page.GrossRevenue)} | تكاليف مسجلة {Money(page.RecordedDirectCost)} | رصيد مسجل {Money(page.RecordedBalance)} | مكتمل {page.RecordedCount} | معلق {page.PendingCount}"
            :$"Gross item revenue {Money(page.GrossRevenue)} | Paired direct costs {Money(page.RecordedDirectCost)} | Recorded balance {Money(page.RecordedBalance)} | Recorded {page.RecordedCount} | Pending {page.PendingCount}";
        data.ReportMeta.AddReportMetaRow(period+" | "+summary+"\n"+(ar?"قبل الخصومات والشحن والتسويات والمصاريف العامة؛ ليس صافي الربح.":"Before discounts, shipping, refunds and overhead; not net profit."));
        using var definition=File.OpenRead(Path.Combine(contentRoot,"Reports","JobProfitability.rdlc"));
        using var report=new LocalReport();
        report.LoadReportDefinition(definition);
        report.DataSources.Add(new ReportDataSource("ReportRows",data.ReportRows));
        report.DataSources.Add(new ReportDataSource("ReportMeta",data.ReportMeta));
        return report.Render(format);
    }
}
