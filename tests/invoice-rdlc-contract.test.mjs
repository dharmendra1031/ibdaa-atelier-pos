import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const a4 = read("src/IbdaaAtelier.Web/Reports/InvoiceA4.rdlc");
const receipt = read("src/IbdaaAtelier.Web/Reports/Invoice80mm.rdlc");
const xsd = read("src/IbdaaAtelier.Web/Reports/DataSets/InvoiceDataSet.xsd");
const mapper = read("src/IbdaaAtelier.Web/Services/InvoiceReportService.cs");
const endpoint = read("src/IbdaaAtelier.Web/Controllers/PosController.cs");
const fulfillment = read("src/IbdaaAtelier.Web/Data/Fresh/FreshSalesFulfillment.cs");
const ci = read(".github/workflows/ci.yml");

test("separate A4 and 80mm RDLC layouts use the same XSD-defined data sources", () => {
    for (const report of [a4, receipt]) {
        assert.match(report, /InvoiceHeader/);
        assert.match(report, /InvoiceLines/);
        assert.match(report, /InvoicePayments/);
        assert.match(report, /GroupExpression/);
        if (report === a4) assert.match(report, /Fields!Details\.Value/);
    }
    assert.match(a4, /<PageWidth>21cm<\/PageWidth>/);
    assert.match(receipt, /<PageWidth>8cm<\/PageWidth>/);
    assert.match(xsd, /msdata:IsDataSet="true"/);
    assert.match(xsd, /name="InvoiceLines"/);
    assert.match(xsd, /name="InvoicePayments"/);
});

test("current receipt uses saved receipt data, permission checks and the RDLC renderer", () => {
    assert.match(fulfillment, /dbo\.FreshCustomerReceipt/);
    assert.match(fulfillment, /InvoiceDataSet Prepare/);
    assert.match(fulfillment, /CanPrintReceipt/);
    assert.match(mapper, /DataSources\.Add\(new ReportDataSource/);
    assert.match(mapper, /report\.Render\("PDF"\)/);
    assert.match(endpoint, /CanPrintReceipt/);
    assert.match(endpoint, /InvoiceReportService\.RenderPdf/);
});

test("Windows CI attempts real RDLC PDF rendering, not just source checks", () => {
    assert.match(ci, /invoice-render:/);
    assert.match(ci, /runs-on: windows-latest/);
    assert.match(ci, /invoice-rdlc-test-pdfs/);
    assert.match(ci, /INVOICE_SMOKE_OUTPUT/);
    assert.match(ci, /dotnet run --project tests\/InvoiceSmoke\/InvoiceSmoke.csproj/);
    assert.match(read("tests/InvoiceSmoke/Program.cs"), /%PDF/);
});

test("invoice uses one number, settings branding and typed payment/change fields", () => {
    const preview = read("src/IbdaaAtelier.Web/Views/Pos/Receipt.cshtml");
    const invoiceSmoke = read("tests/InvoiceSmoke/Program.cs");
    assert.match(fulfillment, /Brand\.Footer/);
    assert.match(fulfillment, /header\["OrderNumber"\]=Invoice/);
    assert.match(xsd, /name="PaymentStatus"/);
    assert.match(xsd, /name="ReceiptFooter"/);
    assert.match(xsd, /name="PaymentId" type="xs:long"/);
    for (const field of ["Tendered", "Change"]) {
        assert.match(xsd, new RegExp('name="' + field + '"'));
    }
    for (const report of [a4]) {
        assert.match(report, /Invoice No \/ رقم الفاتورة/);
        assert.match(report, /Fields!PaymentStatus\.Value/);
        assert.match(report, /Fields!ReceiptFooter\.Value/);
        assert.match(report, /Fields!Tendered\.Value/);
        assert.match(report, /Fields!Change\.Value/);
        assert.match(report, /GroupExpression>=Fields!PaymentId\.Value/);
        assert.doesNotMatch(report, /Order No \/ رقم الطلب/);
    }
    assert.match(receipt, /<Image Name="ShopLogo">/);
    assert.match(receipt, /Invoice No\./);
    assert.match(receipt, /Fields!PaymentStatus\.Value/);
    for (const prefix of ["IBD-S-", "IBD-H-", "IBD-W-"]) assert.ok(receipt.includes(prefix));
    assert.match(receipt, /<EmbeddedImage Name="ClientMonogram">/);
    for(const thermal of [receipt,read("src/IbdaaAtelier.Web/Reports/Invoice80mmAr.rdlc")]){
        assert.match(thermal, /<Image Name="WebsiteQr"><Source>Database<\/Source>/);
        assert.match(thermal, /Fields!WebsiteQr\.Value/);
        assert.doesNotMatch(thermal, /<EmbeddedImage Name="WebsiteQr">/);
    }
    assert.match(xsd,/name="WebsiteQr" type="xs:base64Binary"/);
    assert.match(fulfillment,/ReceiptWebsiteQr\.Create\(Brand\.Website\)/);
    for (const report of [a4, receipt, read("src/IbdaaAtelier.Web/Reports/Invoice80mmAr.rdlc")]) {
        assert.match(report, /Fields!WhatsApp\.Value/);
        assert.match(report, /Fields!Website\.Value/);
        assert.match(report, /<Image Name="ShopLogo"><Source>Database<\/Source>/);
    }
    assert.match(fulfillment, /header\["WhatsApp"\]=Brand\.WhatsApp/);
    assert.match(mapper, /ClientMonogram/);
    assert.match(receipt, /Fields!LineKind\.Value &lt;&gt; "Item"/);
    for (const field of ["SalesChannel","CashierName","Location","VisitArea","TailorNames","NetSubtotal","ShippingCharge","ReceiptPaymentMethod","SizeName","ColourName","LineKind"]) {
        assert.ok(xsd.includes(`name="${field}"`));
        assert.ok(receipt.includes(`Fields!${field}.Value`));
    }
    assert.doesNotMatch(receipt, /Fields!Details\.Value|Regex\.Match/);
    assert.doesNotMatch(receipt, /<Value>Discount \/|<Value>Refund \/|<Value>PAYMENTS \/|<Code>/);
    assert.match(preview, /asp-route-paper="80mm"/);
    assert.match(preview, /asp-route-paper="a4"/);
    assert.match(invoiceSmoke, /"Cash", "10\.000"/);
    assert.match(invoiceSmoke, /"WAMD", "5\.000"/);
    assert.match(invoiceSmoke, /"KNET", "10\.000"/);
});


test("Arabic 80mm is a static RTL copy using the existing renderer and dataset", () => {
    const arabic = read("src/IbdaaAtelier.Web/Reports/Invoice80mmAr.rdlc");
    assert.match(arabic, /<Language>ar-KW<\/Language>/);
    assert.match(arabic, /<PageWidth>8cm<\/PageWidth>/);
    assert.match(arabic, /<LayoutDirection>RTL<\/LayoutDirection>/);
    assert.match(arabic, /<Direction>RTL<\/Direction>/);
    assert.match(arabic, /Fields!NameAr\.Value/);
    assert.match(arabic, /Fields!ReceiptPaymentMethodAr\.Value/);
    for (const field of ["CashierNameAr","TailorNamesAr","SizeNameAr","ColourNameAr"]) {
        assert.ok(xsd.includes(`name="${field}"`));
        assert.ok(arabic.includes(`Fields!${field}.Value`));
    }
    assert.match(xsd, /name="ReceiptPaymentMethodAr"/);
    assert.match(mapper, /CurrentUICulture\.TwoLetterISOLanguageName/);
    assert.match(mapper, /Invoice80mmAr\.rdlc/);
    assert.match(ci, /Reports\/Invoice80mmAr\.rdlc/);
});


test("POS checkout and fallback invoice link open the existing 80mm PDF endpoint", () => {
    const booking = read("src/IbdaaAtelier.Web/Views/Pos/Booking.cshtml");
    assert.ok(booking.includes('data-receipt="@(canReceipt?Url.Action("ReceiptPdf",new{paper="80mm"}):null)"'));
    assert.match(booking, /id="booking-receipt" asp-action="ReceiptPdf" asp-route-paper="80mm" target="_blank" rel="noopener"/);
    assert.match(endpoint, /HttpGet\("\/pos\/receipt-pdf"\)/);
    assert.match(read("src/IbdaaAtelier.Web/wwwroot/js/fresh-booking.js"), /receiptTab\.location\.replace\(url\.href\)/);
});
