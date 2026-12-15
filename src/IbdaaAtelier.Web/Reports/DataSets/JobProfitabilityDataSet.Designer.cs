using System.Data;
using System.Globalization;
namespace IbdaaAtelier.Web.Reports.DataSets;

// Fixed schema paired with JobProfitabilityDataSet.xsd.
public sealed class JobProfitabilityDataSet : DataSet
{
    public JobProfitabilityDataSet()
    {
        DataSetName=nameof(JobProfitabilityDataSet);Locale=CultureInfo.InvariantCulture;
        ReportRows=new();ReportMeta=new();Tables.Add(ReportRows);Tables.Add(ReportMeta);
    }
    public ReportRowsDataTable ReportRows { get; }
    public ReportMetaDataTable ReportMeta { get; }
    public sealed class ReportRowsDataTable : DataTable
    {
        internal ReportRowsDataTable():base("ReportRows")
        {
            Columns.Add("Job",typeof(string)).AllowDBNull=false;
            Columns.Add("Product",typeof(string)).AllowDBNull=false;
            Columns.Add("Kind",typeof(string)).AllowDBNull=false;
            Columns.Add("Tailor",typeof(string)).AllowDBNull=false;
            Columns.Add("Revenue",typeof(decimal)).AllowDBNull=false;
            Columns.Add("Material",typeof(decimal)).AllowDBNull=true;
            Columns.Add("Labour",typeof(decimal)).AllowDBNull=true;
            Columns.Add("Balance",typeof(decimal)).AllowDBNull=true;
            Columns.Add("Status",typeof(string)).AllowDBNull=false;
        }
        protected override Type GetRowType()=>typeof(ReportRowsRow);
        protected override DataRow NewRowFromBuilder(DataRowBuilder builder)=>new ReportRowsRow(builder);
        public ReportRowsRow AddReportRowsRow(string job,string product,string kind,string tailor,decimal revenue,decimal? material,decimal? labour,decimal? balance,string status)
        {
            var row=(ReportRowsRow)NewRow();
            row.Job=job;
            row.Product=product;
            row.Kind=kind;
            row.Tailor=tailor;
            row.Revenue=revenue;
            row.Material=material;
            row.Labour=labour;
            row.Balance=balance;
            row.Status=status;
            Rows.Add(row);return row;
        }
    }
    public sealed class ReportRowsRow : DataRow
    {
        internal ReportRowsRow(DataRowBuilder builder):base(builder){}
        public string Job { get => (string)this["Job"]; set => this["Job"] = value; }
        public string Product { get => (string)this["Product"]; set => this["Product"] = value; }
        public string Kind { get => (string)this["Kind"]; set => this["Kind"] = value; }
        public string Tailor { get => (string)this["Tailor"]; set => this["Tailor"] = value; }
        public decimal Revenue { get => (decimal)this["Revenue"]; set => this["Revenue"] = value; }
        public decimal? Material { get => IsNull("Material")?null:(decimal)this["Material"]; set => this["Material"] = (object?)value??DBNull.Value; }
        public decimal? Labour { get => IsNull("Labour")?null:(decimal)this["Labour"]; set => this["Labour"] = (object?)value??DBNull.Value; }
        public decimal? Balance { get => IsNull("Balance")?null:(decimal)this["Balance"]; set => this["Balance"] = (object?)value??DBNull.Value; }
        public string Status { get => (string)this["Status"]; set => this["Status"] = value; }
    }
    public sealed class ReportMetaDataTable : DataTable
    {
        internal ReportMetaDataTable():base("ReportMeta"){Columns.Add("Period",typeof(string)).AllowDBNull=false;}
        protected override Type GetRowType()=>typeof(ReportMetaRow);
        protected override DataRow NewRowFromBuilder(DataRowBuilder builder)=>new ReportMetaRow(builder);
        public ReportMetaRow AddReportMetaRow(string period){var row=(ReportMetaRow)NewRow();row.Period=period;Rows.Add(row);return row;}
    }
    public sealed class ReportMetaRow : DataRow
    {
        internal ReportMetaRow(DataRowBuilder builder):base(builder){}
        public string Period {get=>(string)this["Period"];set=>this["Period"]=value;}
    }
}
