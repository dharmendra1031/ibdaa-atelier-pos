using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace IbdaaAtelier.Web.Services;

// Reads the original bilingual website invoice template, not scanned images.
// A PDF is only a source for a POS draft; no customer, payment or order is saved here.
public static class WebsiteInvoicePdf
{
    public sealed record Measurement(string Name,string Unit,string Value);
    public sealed record Item(string Name,string Size,string? Colour,int Quantity,decimal Price,List<Measurement> Measurements,string? Notes);
    public sealed record Invoice(string Reference,string CustomerName,string Mobile,string? Email,string CountryCode,string Area,string Block,string Street,string House,string? Apartment,string? Notes,List<Item> Items,decimal Total);
    private sealed record Glyph(string Value,double X,double Y,double Left,double Right);
    private sealed class Row(double width,double y)
    {
        public double Y=>y;
        public List<Glyph> Glyphs {get;}=[];
        private IEnumerable<Glyph> Part(double left,double right)=>Glyphs.Where(g=>g.X>=width*left&&g.X<width*right);
        public string Compact(double left=0,double right=1)=>string.Concat(Part(left,right).OrderBy(g=>g.X).Select(g=>Clean(g.Value)));
        public string Text(double left,double right,bool rtl)
        {
            var glyphs=(rtl?Part(left,right).OrderByDescending(g=>g.X):Part(left,right).OrderBy(g=>g.X)).ToArray();
            var text=new StringBuilder();
            Glyph? previous=null;
            foreach(var g in glyphs)
            {
                if(previous is not null&&(rtl?previous.Left-g.Right:g.Left-previous.Right)>1.6)text.Append(' ');
                text.Append(Clean(g.Value));previous=g;
            }
            return (rtl?Regex.Replace(text.ToString(),@"[A-Za-z0-9]+(?:[./-][A-Za-z0-9]+)*",m=>Reverse(m.Value)):text.ToString()).Trim();
        }
    }
    private static string Clean(string s)
    {
        var result=new StringBuilder();
        foreach(var c in s.Normalize(NormalizationForm.FormKC))
        {
            if(char.IsWhiteSpace(c)||char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark)continue;
            var n=char.GetNumericValue(c);
            result.Append(char.IsDigit(c)&&n>=0&&n<=9?(char)('0'+(int)n):c);
        }
        return result.ToString();
    }
    private static string Reverse(string s)=>new(s.Reverse().ToArray());
    private static bool Arabic(string s)=>s.Any(c=>c is >= '\u0600' and <= '\u06ff');
    private static FormatException Invalid(string stage="format")=>new(stage);
    private static decimal Amount(string s)
    {
        var m=Regex.Match(s,@"(?<!\d)(\d+\.\d{3})KD",RegexOptions.IgnoreCase);
        if(!m.Success||!decimal.TryParse(m.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value))throw Invalid();
        return value;
    }
    private static bool Has(Row row,string label)=>row.Compact().Contains(label,StringComparison.OrdinalIgnoreCase);
    private static string Address(List<Row> rows,string label,bool optional=false)
    {
        var matches=rows.Where(r=>r.Compact(0,.49).StartsWith(label+":",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1){if(optional&&matches.Length==0)return "";throw Invalid("address");}
        var row=matches[0];var value=row.Compact(0,.49)[(label.Length+1)..];
        if(Arabic(value))value=Reverse(value);
        if(value.Length==0&&!optional)throw Invalid("address");
        return value;
    }

    public static Invoice Read(byte[] bytes,CancellationToken ct=default)
    {
        if(bytes.Length<5||!bytes.AsSpan(0,5).SequenceEqual("%PDF-"u8))throw Invalid();
        using var document=PdfDocument.Open(bytes);
        if(document.NumberOfPages is <1 or >20)throw Invalid();
        var rows=new List<Row>();
        foreach(var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            if(page.Letters.Count>50000)throw Invalid();
            Row? current=null;
            var glyphs=page.Letters.Where(l=>Clean(l.Value).Length>0).Select(l=>
            {
                // Type3 fonts can have a font-wide bounding box. Use the actual text advance instead.
                var left=Math.Min((double)l.StartBaseLine.X,(double)l.EndBaseLine.X);var right=Math.Max((double)l.StartBaseLine.X,(double)l.EndBaseLine.X);
                return new Glyph(l.Value,(left+right)/2,(double)l.StartBaseLine.Y,left,right);
            }).OrderByDescending(g=>g.Y);
            foreach(var g in glyphs)
            {
                if(current is null||current.Y-g.Y>5){current=new Row((double)page.Width,g.Y);rows.Add(current);}
                current.Glyphs.Add(g);
            }
        }
        var references=rows.SelectMany(r=>Regex.Matches(r.Compact(),@"IBD-\d{4}-\d+").Cast<Match>().Select(m=>m.Value)).Distinct().ToArray();
        if(references.Length!=1)throw Invalid("reference");
        var bill=rows.FindIndex(r=>Has(r,"BILLTO"));var ship=rows.FindIndex(r=>Has(r,"SHIPPINGADDRESS"));
        var itemsStart=rows.FindIndex(r=>Has(r,"ITEMS"));var subtotal=rows.FindIndex(r=>Has(r,"Subtotal"));
        if(bill<0||ship<=bill||itemsStart<=ship||subtotal<=itemsStart)throw Invalid("sections");
        var customerRows=rows.Skip(bill+1).Take(ship-bill-1).Where(r=>r.Compact(0,.49).Length>0).ToArray();
        if(customerRows.Length<2)throw Invalid("customer");
        var customerName=customerRows[0].Text(0,.49,Arabic(customerRows[0].Compact(0,.49)));
        var mobile=customerRows.Skip(1).Select(r=>r.Compact(0,.49)).FirstOrDefault(s=>Regex.IsMatch(s,@"^\+?\d{8,15}$"))??throw Invalid("customer");
        var email=customerRows.Skip(1).Select(r=>r.Compact(0,.49)).FirstOrDefault(s=>Regex.IsMatch(s,@"^[^@\s]+@[^@\s]+\.[^@\s]+$"));
        var addressRows=rows.Skip(ship+1).Take(itemsStart-ship-1).ToList();
        // Only the verified Kuwait address layout is accepted in this first version.
        if(!Address(addressRows,"Country").Equals("Kuwait",StringComparison.OrdinalIgnoreCase))throw Invalid("country");
        var area=Address(addressRows,"Area");var block=Address(addressRows,"Block");
        var street=Address(addressRows,"Street");var house=Address(addressRows,"House");var apartment=Address(addressRows,"Apt",true);
        var deliveryNotes=addressRows.FirstOrDefault(r=>r.Compact().Contains("تاظحالم"))?.Text(0,1,true);
        var positions=Enumerable.Range(itemsStart+1,subtotal-itemsStart-1).Where(i=>rows[i].Compact(.49).Contains("Size:",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(positions.Length is <1 or >20)throw Invalid("items");
        var items=new List<Item>();
        for(int i=0;i<positions.Length;i++)
        {
            var index=positions[i];var end=i+1<positions.Length?positions[i+1]-1:subtotal;
            var nameRow=rows[index-1];var name=nameRow.Text(.49,1,Arabic(nameRow.Compact(.49)));
            var option=rows[index].Compact(.49);
            var size=Regex.Match(option,@"Size:([A-Za-z0-9-]+)",RegexOptions.IgnoreCase);
            if(name.Length==0||!size.Success)throw Invalid("items");
            var details=rows.Skip(index+1).Take(end-index-1).ToList();
            var money=details.Select(r=>(Row:r,Match:Regex.Match(r.Compact(0,.49),@"^(\d+\.\d{3})KD(\d+\.\d{3})KD(\d+)$",RegexOptions.IgnoreCase))).Where(x=>x.Match.Success).ToArray();
            if(money.Length!=1||!int.TryParse(money[0].Match.Groups[3].Value,out var quantity)||quantity is <1 or >20)throw Invalid("price");
            var price=decimal.Parse(money[0].Match.Groups[2].Value,CultureInfo.InvariantCulture);
            if(price<=0||decimal.Parse(money[0].Match.Groups[1].Value,CultureInfo.InvariantCulture)!=quantity*price)throw Invalid("price");
            var measureHeader=details.FindIndex(r=>Has(r,"MEASUREMENTS"));
            var measurements=new List<Measurement>();string? colour=null;
            var colourAt=option.IndexOf("Color",StringComparison.OrdinalIgnoreCase);
            if(colourAt>=0)
            {
                var prefix=option[..colourAt].TrimEnd(':');
                colour=Arabic(prefix)?Reverse(prefix):prefix;
                if(measureHeader>0)colour+=" "+string.Join(" ",details.Take(measureHeader).Where(r=>r!=money[0].Row).Select(r=>r.Text(.49,1,true)));
                colour=colour.Trim();
            }
            var noteAt=details.FindIndex(r=>r.Compact(.49).Contains("ةظحالم")||r.Compact(.49).Contains("📝"));
            if(measureHeader>=0)
            {
                foreach(var row in details.Skip(measureHeader+1).Take((noteAt>=0?noteAt:details.Count)-measureHeader-1))
                {
                    var cell=row.Compact(.49);
                    if(cell.Length==0)continue;
                    // PDF text extraction can preserve or mirror the unit parentheses in RTL rows.
                    var matches=Regex.Matches(cell,@"(\d+(?:\.\d+)?):(?:\((?<unit>[^()]+)\)|\)(?<unit>[^()]+)\()(?<name>.+?)(?=\d+(?:\.\d+)?:[()]|$)");
                    if(matches.Count==0||string.Concat(matches.Select(m=>m.Value))!=cell)throw Invalid("measurements");
                    foreach(Match m in matches)
                        measurements.Add(new(Reverse(m.Groups["name"].Value),Reverse(m.Groups["unit"].Value),m.Groups[1].Value));
                }
                if(measurements.Count==0)throw Invalid("measurements");
            }
            var notes=noteAt<0?null:string.Join(" ",details.Skip(noteAt).Select(r=>r.Text(.49,1,true)).Where(s=>s.Length>0));
            items.Add(new(name,size.Groups[1].Value,colour,quantity,price,measurements,notes));
        }
        var sum=items.Sum(x=>x.Price*x.Quantity);
        if(Amount(rows[subtotal].Compact())!=sum)throw Invalid("totals");
        var shippingRow=rows.Skip(subtotal+1).FirstOrDefault(r=>Has(r,"Shipping"))??throw Invalid();
        var shipping=Has(shippingRow,"FREE")?0:Amount(shippingRow.Compact());
        var totalRow=rows.Skip(subtotal+1).FirstOrDefault(r=>Has(r,"Total")&&!Has(r,"Subtotal"))??throw Invalid();
        var total=Amount(totalRow.Compact());
        if(total!=sum+shipping)throw Invalid("totals");
        if(customerName.Length is <1 or >120)throw Invalid("customer");
        return new(references[0],customerName,mobile,email,"KW",area,block,street,house,apartment,deliveryNotes,items,total);
    }
}
