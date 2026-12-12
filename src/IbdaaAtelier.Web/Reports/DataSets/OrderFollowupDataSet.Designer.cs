using System.Data;
using System.Globalization;

namespace IbdaaAtelier.Web.Reports.DataSets;

// Fixed, compiled schema corresponding to OrderFollowupDataSet.xsd.
// Like a conventional typed DataSet, only row values vary between requests.
public sealed class OrderFollowupDataSet : DataSet
{
    public OrderFollowupDataSet()
    {
        DataSetName = nameof(OrderFollowupDataSet);
        Locale = CultureInfo.InvariantCulture;
        ReportRows = new ReportRowsDataTable();
        ReportMeta = new ReportMetaDataTable();
        Tables.Add(ReportRows);
        Tables.Add(ReportMeta);
    }

    public ReportRowsDataTable ReportRows { get; }
    public ReportMetaDataTable ReportMeta { get; }

    public sealed class ReportRowsDataTable : DataTable
    {
        internal ReportRowsDataTable() : base("ReportRows")
        {
            Columns.Add("Invoice", typeof(string)).AllowDBNull = false;
            Columns.Add("Customer", typeof(string)).AllowDBNull = false;
            Columns.Add("Garment", typeof(string)).AllowDBNull = false;
            Columns.Add("Quantity", typeof(int)).AllowDBNull = false;
            Columns.Add("Channel", typeof(string)).AllowDBNull = false;
            Columns.Add("Tailor", typeof(string)).AllowDBNull = false;
            Columns.Add("Status", typeof(string)).AllowDBNull = false;
            Columns.Add("Due", typeof(string)).AllowDBNull = false;
            Columns.Add("Alert", typeof(string)).AllowDBNull = false;
        }

        protected override Type GetRowType() => typeof(ReportRowsRow);
        protected override DataRow NewRowFromBuilder(DataRowBuilder builder) => new ReportRowsRow(builder);

        public ReportRowsRow AddReportRowsRow(string invoice, string customer, string garment, int quantity, string channel, string tailor, string status, string due, string alert)
        {
            var row = (ReportRowsRow)NewRow();
            row.Invoice = invoice;
            row.Customer = customer;
            row.Garment = garment;
            row.Quantity = quantity;
            row.Channel = channel;
            row.Tailor = tailor;
            row.Status = status;
            row.Due = due;
            row.Alert = alert;
            Rows.Add(row);
            return row;
        }
    }

    public sealed class ReportRowsRow : DataRow
    {
        internal ReportRowsRow(DataRowBuilder builder) : base(builder) { }

        public string Invoice { get => (string)this["Invoice"]; set => this["Invoice"] = value; }
        public string Customer { get => (string)this["Customer"]; set => this["Customer"] = value; }
        public string Garment { get => (string)this["Garment"]; set => this["Garment"] = value; }
        public int Quantity { get => (int)this["Quantity"]; set => this["Quantity"] = value; }
        public string Channel { get => (string)this["Channel"]; set => this["Channel"] = value; }
        public string Tailor { get => (string)this["Tailor"]; set => this["Tailor"] = value; }
        public string Status { get => (string)this["Status"]; set => this["Status"] = value; }
        public string Due { get => (string)this["Due"]; set => this["Due"] = value; }
        public string Alert { get => (string)this["Alert"]; set => this["Alert"] = value; }
    }

    public sealed class ReportMetaDataTable : DataTable
    {
        internal ReportMetaDataTable() : base("ReportMeta")
        {
            Columns.Add("Period", typeof(string)).AllowDBNull = false;
        }

        protected override Type GetRowType() => typeof(ReportMetaRow);
        protected override DataRow NewRowFromBuilder(DataRowBuilder builder) => new ReportMetaRow(builder);

        public ReportMetaRow AddReportMetaRow(string period)
        {
            var row = (ReportMetaRow)NewRow();
            row.Period = period;
            Rows.Add(row);
            return row;
        }
    }

    public sealed class ReportMetaRow : DataRow
    {
        internal ReportMetaRow(DataRowBuilder builder) : base(builder) { }

        public string Period { get => (string)this["Period"]; set => this["Period"] = value; }
    }
}
