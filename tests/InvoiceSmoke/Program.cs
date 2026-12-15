using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Services;
using IbdaaAtelier.Web.Reports.DataSets;
using Microsoft.Reporting.NETCore;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
    "..", "..", "..", "..", "..", "src", "IbdaaAtelier.Web", "Reports"));
if (!Directory.Exists(root))
    throw new InvalidOperationException("Report definitions not found: " + root);

var data = new InvoiceDataSet(Path.Combine(root, "DataSets", "InvoiceDataSet.xsd"));
var header = data.Header.NewRow();
foreach (System.Data.DataColumn column in data.Header.Columns)
{
    if (column.ColumnName == "Logo" || column.ColumnName == "WebsiteQr") header[column] = DBNull.Value;
    else header[column] = column.ColumnName switch
    {
        "OrderNumber" => "123",
        "BusinessName" => "TEST REPORT - IBDAA Atelier",
        "BusinessNameAr" => "إبداع أتيليه",
        "CustomerName" => "Arabic and English Customer",
        "CustomerNameAr" => "عميل عربي",
        "ShopAddress" => "Test address, Kuwait",
        "ShopAddressAr" => "عنوان اختبار - الكويت",
        "ShopMobile" => "00000000",
        "ShopEmail" => "invoice-test@example.invalid",
        "CustomerMobile" => "00000000",
        "OrderDate" => "11-11-2026 10:00",
        "DeliveryDate" => "15-11-2026",
        "Total" => "80.000",
        "Paid" => "25.000",
        "Refunded" => "0.000",
        "Balance" => "55.000",
        "LogoMime" => "image/png",
        "Website" => "https://example.com/atelier",
        "WhatsApp" => "+96550001234",
        "PaymentStatus" => "PARTIALLY PAID / مدفوع جزئياً",
        "ReceiptFooter" => "Thank you for visiting IBDAA Atelier / شكراً لزيارتكم",
        "SalesChannel" => "",
        "CashierName" => "",
        "CashierNameAr" => "",
        "TailorNamesAr" => "",
        "Location" => "Test address, Kuwait",
        "VisitArea" => "",
        "TailorNames" => "",
        "NetSubtotal" => "80.000",
        "ShippingCharge" => "0.000",
        "ReceiptPaymentMethod" => "Cash / WAMD / KNET",
        "ReceiptPaymentMethodAr" => "نقداً / WAMD / KNET",
        _ => "11-11-2026"
    };
}
// Small in-memory test logo; no client image or live filesystem is used.
header["Logo"] = Convert.FromBase64String(
    "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAABHUlEQVR42u3bvQnCQBjG8cuR0oAgYmXhAqYVXMHaEdI5gaXYOoBzuIAjmM5OsBYERbGKAxhzuWjg3rv/W4Z8vb978kG4REVRqJBLq8ALAAACr7jJRlmSOnvn3N4Okc36kc1TwOXGm0JoH5u3OV9jAqQ1bpsGngK+j76pD+1786Z+uARCGP2qvkgAAAAAAAAAAAAAAAAAABBkxW0fYJ3vVH80/Hk/r8dTLQYTEgAAAMLuAcvxrHR5p9dVm9P+Y/lqOlfn/EgCAAAAAAAAAAAAAAAAAAAAAABA8PeAb3W/XFWWpCQAAAAAcA/Adsq5lCrriwTYaPk2+sYE+ILAdPmKqv3LjMT5w3USrP+5M2nNWyVAShpa/WuMN0EAAPCu3ksZVtkJgHPYAAAAAElFTkSuQmCC");
header["WebsiteQr"]=ReceiptWebsiteQr.Create((string)header["Website"])!;
data.Header.Rows.Add(header);
data.Lines.Rows.Add(1, "Long dress alteration with custom sleeves", "تعديل فستان بأكمام مخصصة",
    "Size: XL\nChest / الصدر: 100 cm\nWaist / الخصر: 85 cm", 2, "40.000", "80.000", "XL", "", "Item", "كبير", "");
data.Payments.Rows.Add(1L, "Cash", "10.000", "11-11-2026 10:00", "15.000", "5.000");
data.Payments.Rows.Add(2L, "WAMD", "5.000", "11-11-2026 10:01", "", "");
data.Payments.Rows.Add(3L, "KNET", "10.000", "11-11-2026 10:02", "", "");

foreach (var name in new[] { "InvoiceA4.rdlc", "Invoice80mm.rdlc", "Invoice80mmAr.rdlc" })
{
    using var report = new LocalReport();
    using var definition = File.OpenRead(Path.Combine(root, name));
    report.LoadReportDefinition(definition);
    report.DataSources.Add(new ReportDataSource("InvoiceHeader", data.Header));
    report.DataSources.Add(new ReportDataSource("InvoiceLines", data.Lines));
    report.DataSources.Add(new ReportDataSource("InvoicePayments", data.Payments));
    var pdf = report.Render("PDF");
    if (pdf.Length < 500 || System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0, 4)) != "%PDF")
        throw new Exception(name + " did not render a PDF.");
    var pages = System.Text.RegularExpressions.Regex.Matches(
        System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count;
    if (pages != 1)
        throw new Exception(name + $" rendered {pages} pages instead of one.");
    Console.WriteLine($"{name}: rendered {pdf.Length} PDF bytes on one page.");
    var outputDirectory = Environment.GetEnvironmentVariable("INVOICE_SMOKE_OUTPUT");
    if (!string.IsNullOrWhiteSpace(outputDirectory))
    {
        Directory.CreateDirectory(outputDirectory);
        await File.WriteAllBytesAsync(Path.Combine(outputDirectory,
            Path.GetFileNameWithoutExtension(name) + "-TEST.pdf"), pdf);
    }
}


// Exercise the same FreshReceipt.Prepare and RenderPdf code used by the
// authenticated FreshAuth receipt endpoint. All data below is synthetic.
var created = new DateTime(2026, 12, 7, 7, 30, 0, DateTimeKind.Utc);
var fresh = new FreshReceipt("IBD-S-CI-TEST", "Synthetic customer", "عميل تجريبي",
    "00000000", created, created.AddDays(5), 80.000m, 5.000m, 2.500m, 77.500m, 1,
    new[] { new FreshReceiptLine("Test garment", "ملابس تجريبية", "XL", "Blue", 2, 40.000m, 80.000m){SizeAr="كبير",ColourAr="أزرق"} },
    new[] {
        new FreshReceiptPayment(1, 1, 1, 20.000m, created, 25.000m, 5.000m),
        new FreshReceiptPayment(2, 1, 2, 10.000m, created, null, null),
        new FreshReceiptPayment(3, 2, 1, 2.000m, created, null, null)
    });
if (fresh.Received != 28.000m || fresh.Refunded != 2.000m || fresh.Outstanding != 49.500m)
    throw new Exception("Fresh partial receipt reconciliation failed.");
var settled = fresh with {
    Status = 6,
    Payments = fresh.Payments.Append(new FreshReceiptPayment(4, 1, 3, 49.500m, created, null, null)).ToArray()
};
if (settled.Received != 77.500m || settled.Outstanding != 0m)
    throw new Exception("Fresh settled receipt reconciliation failed.");
var branded=fresh with {Brand=fresh.Brand with {Website="https://example.com/atelier",WhatsApp="+96550001234"}};
var defaultQr=ReceiptWebsiteQr.Create(fresh.Brand.Website)!;
var changedQr=ReceiptWebsiteQr.Create(branded.Brand.Website)!;
if(!changedQr.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})||
   defaultQr.SequenceEqual(changedQr)||!changedQr.SequenceEqual(ReceiptWebsiteQr.Create(branded.Brand.Website)!)||
   ReceiptWebsiteQr.Create("") is not null||ReceiptWebsiteQr.Create("javascript:alert(1)") is not null)
    throw new Exception("SET-02C QR PNG, changed website or blank/invalid suppression failed");
var noWebsite=fresh with {Brand=fresh.Brand with {Website=""}};
using(var noQrData=noWebsite.Prepare(Path.Combine(root,"DataSets","InvoiceDataSet.xsd")))
    if(!noQrData.Header.Rows[0].IsNull("WebsiteQr"))throw new Exception("SET-02C blank website QR must be absent");
Console.WriteLine("SET-02C QR PNG PASS: current website, changed URL, repeatability and blank/invalid suppression");
using(var brandData=branded.Prepare(Path.Combine(root,"DataSets","InvoiceDataSet.xsd"),(byte[])header["Logo"],"image/png"))
{
    if(!((byte[])brandData.Header.Rows[0]["Logo"]).SequenceEqual((byte[])header["Logo"])||(string)brandData.Header.Rows[0]["LogoMime"]!="image/png")throw new Exception("SET-02B typed logo mapping failed");
    if(!((byte[])brandData.Header.Rows[0]["WebsiteQr"]).SequenceEqual(changedQr))throw new Exception("SET-02C typed QR mapping failed");
    if((string)brandData.Header.Rows[0]["Website"]!=branded.Brand.Website||(string)brandData.Header.Rows[0]["WhatsApp"]!=branded.Brand.WhatsApp)
        throw new Exception("SET-02A contact dataset mismatch");
}
foreach (var scenario in new[] { (Name: "partial", Receipt: fresh), (Name: "settled", Receipt: settled), (Name:"branding",Receipt:branded), (Name:"no-website",Receipt:noWebsite) })
{
    using var mapped = scenario.Receipt.Prepare(Path.Combine(root, "DataSets", "InvoiceDataSet.xsd"),
        scenario.Name=="branding"?(byte[])header["Logo"]:null,scenario.Name=="branding"?"image/png":null);
    var h = mapped.Header.Rows[0];
    if ((string)h["OrderNumber"] != scenario.Receipt.Invoice ||
        (string)h["Total"] != "77.500" ||
        (string)h["Paid"] != FreshReceipt.Money(scenario.Receipt.Received) ||
        (string)h["Refunded"] != "2.000" ||
        (string)h["Balance"] != FreshReceipt.Money(scenario.Receipt.Outstanding) ||
        mapped.Lines.Rows.Count != 3 || mapped.Payments.Rows.Count != scenario.Receipt.Payments.Count)
        throw new Exception("Fresh receipt RDLC dataset mismatch: " + scenario.Name);
    foreach (var paper in new[] { "a4", "80mm" })
    {
        var pdf = InvoiceReportService.RenderPdf(mapped, paper, Directory.GetParent(root)!.FullName);
        if (pdf.Length < 500 || System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0, 4)) != "%PDF")
            throw new Exception("Fresh receipt PDF failed: " + scenario.Name + " " + paper);
        var pages = System.Text.RegularExpressions.Regex.Matches(
            System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count;
        if (pages < 1) throw new Exception("Fresh receipt PDF has no pages.");
        Console.WriteLine($"FRESH RECEIPT PDF PASS: {scenario.Name}, {paper}, {pages} pages.");
        var output = Environment.GetEnvironmentVariable("INVOICE_SMOKE_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, $"Fresh-{scenario.Name}-{paper}-TEST.pdf"), pdf);
        }
    }
}
Console.WriteLine("FRESH RECEIPT DATASET PASS: partial and settled payments, discount, delivery, recorded refund and exact KWD balances.");

// Render each channel with the existing typed dataset.
foreach (var channel in new[] { "S", "H", "W" })
{
    var sample = fresh with {
        Invoice = $"IBD-{channel}-00101",
        SalesChannel = channel switch { "S" => "Shop", "H" => "Home Visit", _ => "Website" },
        CashierName = "Synthetic cashier", VisitArea = channel == "H" ? "Synthetic area" : "",
        TailorNames = "Synthetic tailor A, Synthetic tailor B"
    };
    using var mapped = sample.Prepare(Path.Combine(root, "DataSets", "InvoiceDataSet.xsd"));
    var headerRow = mapped.Header.Rows[0];
    if ((string)headerRow["SalesChannel"] != sample.SalesChannel ||
        (string)headerRow["CashierName"] != sample.CashierName ||
        (string)headerRow["VisitArea"] != sample.VisitArea ||
        (string)headerRow["TailorNames"] != sample.TailorNames ||
        (string)headerRow["NetSubtotal"] != "75.000" ||
        (string)headerRow["ShippingCharge"] != "2.500" ||
        (string)headerRow["ReceiptPaymentMethod"] != "Cash / KNET" ||
        (string)mapped.Lines.Rows[0]["SizeName"] != "XL" ||
        (string)mapped.Lines.Rows[0]["ColourName"] != "Blue" ||
        (string)mapped.Lines.Rows[1]["LineKind"] != "Discount" ||
        (string)mapped.Lines.Rows[2]["LineKind"] != "Shipping")
        throw new Exception("Typed channel dataset mismatch: " + channel);
    var pdf = InvoiceReportService.RenderPdf(mapped, "80mm", Directory.GetParent(root)!.FullName);
    if (pdf.Length < 500 || System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0,4)) != "%PDF") throw new Exception("Channel receipt failed: " + channel);
    var pages = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count;
    if (pages != 1) throw new Exception("Channel receipt expected one page: " + channel);
    var output = Environment.GetEnvironmentVariable("INVOICE_SMOKE_OUTPUT");
    if (!string.IsNullOrWhiteSpace(output)) { Directory.CreateDirectory(output); await File.WriteAllBytesAsync(Path.Combine(output,$"Client-{channel}-80mm-TEST.pdf"),pdf); }
    Console.WriteLine("CLIENT CHANNEL RDLC RENDER PASS: " + channel);
}

// Verify the actual culture-based renderer with the shared saved receipt dataset.
var previousCulture=System.Globalization.CultureInfo.CurrentUICulture;
try
{
    foreach(var culture in new[]{"en-US","ar-KW"})
    {
        System.Globalization.CultureInfo.CurrentUICulture=new System.Globalization.CultureInfo(culture);
        foreach(var scenario in new[]{branded,noWebsite})
        {
            using var brandedData=scenario.Prepare(Path.Combine(root,"DataSets","InvoiceDataSet.xsd"),(byte[])header["Logo"],"image/png");
            foreach(var paper in new[]{"a4","80mm"})
            {
                var brandedPdf=InvoiceReportService.RenderPdf(brandedData,paper,Directory.GetParent(root)!.FullName);
                if(brandedPdf.Length<500||System.Text.Encoding.ASCII.GetString(brandedPdf.AsSpan(0,4))!="%PDF")
                    throw new Exception("SET-02B/C native branded PDF failed "+culture+" "+paper);
                var count=System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(brandedPdf),@"/Type\s*/Page\b").Count;
                if(count!=1)throw new Exception("SET-02B/C native branded PDF pagination failed "+culture+" "+paper);
                Console.WriteLine($"SET-02B/C NATIVE BRANDED PDF PASS: {culture}, {paper}, website={(scenario.Brand.Website.Length>0?"set":"blank")}");
            }
        }
    }
}
finally{System.Globalization.CultureInfo.CurrentUICulture=previousCulture;}
try
{
    System.Globalization.CultureInfo.CurrentUICulture=System.Globalization.CultureInfo.GetCultureInfo("ar-KW");
    foreach(var channel in new[]{"S","H","W"})
    {
        var sample=fresh with {Invoice=$"IBD-{channel}-00101",SalesChannel=channel=="S"?"Shop":channel=="H"?"Home Visit":"Website",CashierName="Cashier",CashierNameAr="أمين الصندوق",VisitArea="الكويت",TailorNames="Tailor",TailorNamesAr="خياط تجريبي"};
        using var mapped=sample.Prepare(Path.Combine(root,"DataSets","InvoiceDataSet.xsd"));
        if((string)mapped.Header.Rows[0]["ReceiptPaymentMethodAr"]!="نقداً / KNET"||(string)mapped.Header.Rows[0]["Total"]!="77.500")
            throw new Exception("Arabic dataset mismatch.");
        if((string)mapped.Header.Rows[0]["CashierNameAr"]!="أمين الصندوق"||(string)mapped.Header.Rows[0]["TailorNamesAr"]!="خياط تجريبي"||(string)mapped.Lines.Rows[0]["SizeNameAr"]!="كبير"||(string)mapped.Lines.Rows[0]["ColourNameAr"]!="أزرق")throw new Exception("Arabic saved names missing.");
        var pdf=InvoiceReportService.RenderPdf(mapped,"80mm",Directory.GetParent(root)!.FullName);
        if(pdf.Length<500||System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0,4))!="%PDF")throw new Exception("Arabic PDF failed: "+channel);
        var pages=System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf),@"/Type\s*/Page\b").Count;
        if(pages!=1)throw new Exception("Arabic channel receipt expected one page: "+channel);
        var output=Environment.GetEnvironmentVariable("INVOICE_SMOKE_OUTPUT");
        if(!string.IsNullOrWhiteSpace(output)){Directory.CreateDirectory(output);await File.WriteAllBytesAsync(Path.Combine(output,$"Arabic-{channel}-80mm-TEST.pdf"),pdf);}
        Console.WriteLine("ARABIC CHANNEL RDLC RENDER PASS: "+channel);
    }
}
finally{System.Globalization.CultureInfo.CurrentUICulture=previousCulture;}


// Ensure the design-time XSD and compiled DataSet cannot drift apart.
using (var design = new System.Data.DataSet())
using (var compiled = new OrderFollowupDataSet())
{
    design.ReadXmlSchema(Path.Combine(root,"DataSets","OrderFollowupDataSet.xsd"));
    if(design.DataSetName!=compiled.DataSetName||design.Tables.Count!=compiled.Tables.Count)
        throw new Exception("Order follow-up DataSet schema mismatch.");
    foreach(System.Data.DataTable expected in design.Tables)
    {
        var actual=compiled.Tables[expected.TableName]??throw new Exception("Missing compiled report table.");
        if(expected.Columns.Count!=actual.Columns.Count)throw new Exception("Report column count mismatch.");
        for(var i=0;i<expected.Columns.Count;i++)
        {
            var e=expected.Columns[i];var c=actual.Columns[i];
            if(e.ColumnName!=c.ColumnName||e.DataType!=c.DataType||e.AllowDBNull!=c.AllowDBNull)
                throw new Exception("Report column schema mismatch: "+e.ColumnName);
        }
    }
    var line=compiled.ReportRows.AddReportRowsRow("IBD-S-TEST","Customer","Garment",2,"Shop","Tailor","Ready","12-12-2026","On time");
    if(line.Quantity!=2||line.Invoice!="IBD-S-TEST")throw new Exception("Typed report row mapping failed.");
    Console.WriteLine("ORDER FOLLOW-UP STATIC XSD AND COMPILED DATASET PASS");
}

// Verify the real operational report renderer, including native Excel output.
var followup=new FreshOrderFollowupPage(created.Date,created.Date.AddDays(5),null,null,null,
    Array.Empty<FreshReportTailor>(),
    new[] { new FreshOrderFollowupRow("IBD-S-00101","Synthetic customer","عميل تجريبي",
        "Test garment","قطعة تجريبية",2,1,"Test tailor","خياط تجريبي",3,created.Date.AddDays(2),1) },false);
foreach(var arabic in new[]{false,true})
{
    var label=arabic?"Arabic":"English";
    var contentRoot=Directory.GetParent(root)!.FullName;
    var pdf=OperationalReportService.RenderOrderFollowup(followup,arabic,"PDF",contentRoot);
    if(pdf.Length<500||System.Text.Encoding.ASCII.GetString(pdf.AsSpan(0,4))!="%PDF")
        throw new Exception("Order follow-up PDF failed: "+label);
    var pages=System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf),@"/Type\s*/Page\b").Count;
    if(pages!=1)throw new Exception("One-line follow-up report expected one PDF page: "+label);
    var xlsx=OperationalReportService.RenderOrderFollowup(followup,arabic,"EXCELOPENXML",contentRoot);
    using var archive=new System.IO.Compression.ZipArchive(new MemoryStream(xlsx),System.IO.Compression.ZipArchiveMode.Read);
    if(archive.GetEntry("xl/workbook.xml") is null||!archive.Entries.Any(e=>e.FullName.StartsWith("xl/worksheets/sheet")&&e.FullName.EndsWith(".xml")))
        throw new Exception("Order follow-up Excel export is not a workbook: "+label);
    var output=Environment.GetEnvironmentVariable("INVOICE_SMOKE_OUTPUT");
    if(!string.IsNullOrWhiteSpace(output))
    {
        Directory.CreateDirectory(output);
        await File.WriteAllBytesAsync(Path.Combine(output,$"OrderFollowup-{label}-TEST.pdf"),pdf);
        await File.WriteAllBytesAsync(Path.Combine(output,$"OrderFollowup-{label}-TEST.xlsx"),xlsx);
    }
    Console.WriteLine("ORDER FOLLOW-UP PDF AND EXCEL PASS: "+label);
}

using(var compiledProfit=new JobProfitabilityDataSet())
using(var designProfit=new System.Data.DataSet())
{
    designProfit.ReadXmlSchema(Path.Combine(root,"DataSets","JobProfitabilityDataSet.xsd"));
    foreach(System.Data.DataTable expected in designProfit.Tables)
    {
        var actual=compiledProfit.Tables[expected.TableName]??throw new Exception("Missing profitability table.");
        if(expected.Columns.Count!=actual.Columns.Count)throw new Exception("Profitability schema column count mismatch.");
        foreach(System.Data.DataColumn e in expected.Columns)
        {
            var actualColumn=actual.Columns[e.ColumnName]??throw new Exception("Missing profitability field.");
            if(e.DataType!=actualColumn.DataType||e.AllowDBNull!=actualColumn.AllowDBNull)throw new Exception("Profitability schema mismatch: "+e.ColumnName);
        }
    }
    var pendingProfit=compiledProfit.ReportRows.AddReportRowsRow("CI-1","Garment","Tailoring","Tailor",25m,null,4m,null,"Pending");
    if(pendingProfit.Material is not null||pendingProfit.Balance is not null)throw new Exception("Pending costs lost.");
}
var profitFixture=new FreshJobProfitabilityPage(created.Date,created.Date,null,null,null,null,Array.Empty<FreshReportTailor>(),
    new[]{new FreshJobProfitabilityRow(1,"IBD-S-00101","Test garment","قطعة تجريبية",2,"Tailor","خياط",new FreshJobFinancialSummary(25m,4m,0m,true)),
          new FreshJobProfitabilityRow(2,"IBD-S-00102","Alteration","تعديل",3,"Tailor","خياط",new FreshJobFinancialSummary(10m,4m,null))},false);
foreach(var arabic in new[]{false,true})
{
    var contentRoot=Directory.GetParent(root)!.FullName;
    var pdfProfit=OperationalReportService.RenderJobProfitability(profitFixture,arabic,"PDF",contentRoot);
    if(pdfProfit.Length<500||System.Text.Encoding.ASCII.GetString(pdfProfit.AsSpan(0,4))!="%PDF")throw new Exception("Profitability PDF failed.");
    var excelProfit=OperationalReportService.RenderJobProfitability(profitFixture,arabic,"EXCELOPENXML",contentRoot);
    using var archiveProfit=new System.IO.Compression.ZipArchive(new MemoryStream(excelProfit),System.IO.Compression.ZipArchiveMode.Read);
    if(archiveProfit.GetEntry("xl/workbook.xml") is null)throw new Exception("Profitability Excel failed.");
    Console.WriteLine("MAT-06B STATIC XSD / PDF / EXCEL PASS: "+(arabic?"Arabic":"English"));
}
