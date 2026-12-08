using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshMeasurementCreateForm
{
    [Range(1,int.MaxValue)] public int ScopeId {get;set;}
    public bool CategoryScope {get;set;}
    [Required,StringLength(40)] public string FieldCode {get;set;}="";
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,StringLength(100)] public string NameAr {get;set;}="";
    [Range(1,3)] public byte InputType {get;set;}=1;
    [StringLength(10)] public string? Unit {get;set;}="cm";
    [Range(typeof(decimal),"0","9999999.99")] public decimal? MinValue {get;set;}
    [Range(typeof(decimal),"0","9999999.99")] public decimal? MaxValue {get;set;}
    [StringLength(1500)] public string? Choices {get;set;}
    public bool IsRequired {get;set;}
    [Range(0,32767)] public short DisplayOrder {get;set;}
}
public sealed class FreshOptionCreateForm
{
    [Range(1,int.MaxValue)] public int ProductId {get;set;}
    [Range(1,2)] public byte OptionType {get;set;}=1;
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,StringLength(100)] public string NameAr {get;set;}="";
    [StringLength(7)] public string? HexCode {get;set;}
    [Range(0,32767)] public short DisplayOrder {get;set;}
}
public sealed partial class FreshProductService
{
    private static void Param(SqlCommand cmd,string name,SqlDbType type,int size,string? value)
        =>cmd.Parameters.Add(name,type,size).Value=(object?)value??DBNull.Value;
    private static void MeasureDecimal(SqlCommand cmd,string name,decimal? value)
    {
        var p=cmd.Parameters.Add(name,SqlDbType.Decimal);p.Precision=9;p.Scale=2;p.Value=(object?)value??DBNull.Value;
    }
    public async Task<int> CreateMeasurementAsync(FreshAuthIdentity actor,FreshMeasurementCreateForm form,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        var id=await InsertMeasurementAsync(conn,tx,actor,form,ct);
        await tx.CommitAsync(ct);
        return id;
    }
    private static async Task<int> InsertMeasurementAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,FreshMeasurementCreateForm form,CancellationToken ct,bool allowActive=false)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        var code=form.FieldCode.Trim().ToUpperInvariant();
        if(!Regex.IsMatch(code,@"\A[A-Z0-9][A-Z0-9_-]{0,39}\z"))throw new ArgumentException("Invalid field code.");
        var name=RequiredName(form.Name);var ar=RequiredName(form.NameAr);
        var unit=string.IsNullOrWhiteSpace(form.Unit)?null:form.Unit.Trim().ToLowerInvariant();
        string? options=null;
        if(form.InputType==1)
        {
            if(unit is not ("cm" or "in" or "mm")||!string.IsNullOrWhiteSpace(form.Choices)||
                (form.MinValue is decimal min && decimal.Round(min,2)!=min)||
                (form.MaxValue is decimal max && decimal.Round(max,2)!=max)||form.MinValue>form.MaxValue)
                throw new ArgumentException("Invalid numeric measurement.");
        }
        else
        {
            if(unit is not null||form.MinValue.HasValue||form.MaxValue.HasValue)throw new ArgumentException("Text and selection do not use numeric limits or units.");
            if(form.InputType==3)
            {
                var choices=(form.Choices??"").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
                if(choices.Length<2||choices.Length>30||choices.Any(x=>x.Length>100)||choices.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=choices.Length)
                    throw new ArgumentException("Enter 2 to 30 unique choices.");
                options=JsonSerializer.Serialize(choices,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
                if(options.Length>4000)throw new ArgumentException("Selection too long.");
            }
            else if(!string.IsNullOrWhiteSpace(form.Choices))throw new ArgumentException("Text does not use choices.");
        }
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCreateDraftMeasurement",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@scope",form.ScopeId);
            cmd.Parameters.Add("@categoryScope",SqlDbType.Bit).Value=form.CategoryScope;
            if(allowActive)cmd.Parameters.Add("@allowActive",SqlDbType.Bit).Value=true;
            Param(cmd,"@code",SqlDbType.VarChar,40,code);
            Param(cmd,"@name",SqlDbType.NVarChar,100,name);Param(cmd,"@ar",SqlDbType.NVarChar,100,ar);
            Param(cmd,"@unit",SqlDbType.VarChar,10,unit);Param(cmd,"@choices",SqlDbType.NVarChar,4000,options);
            cmd.Parameters.Add("@type",SqlDbType.TinyInt).Value=form.InputType;
            MeasureDecimal(cmd,"@min",form.MinValue);MeasureDecimal(cmd,"@max",form.MaxValue);
            cmd.Parameters.Add("@required",SqlDbType.Bit).Value=form.IsRequired;
            cmd.Parameters.Add("@display",SqlDbType.SmallInt).Value=form.DisplayOrder;
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await AuditCreate(conn,tx,actor,id,113,6,"Measurement.DraftCreate",JsonSerializer.Serialize(new {Code=code,Name=name,NameAr=ar,form.ScopeId,form.CategoryScope,form.InputType,Unit=unit,form.MinValue,form.MaxValue,Choices=options,form.IsRequired,form.DisplayOrder}),ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627 or 52332){throw new FreshCatalogueDuplicateException();}
        catch(SqlException ex) when(ex.Number==52330){throw new ArgumentException("Invalid or active measurement scope.");}
    }
    public async Task<int> CreateOptionAsync(FreshAuthIdentity actor,FreshOptionCreateForm form,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        var id=await InsertOptionAsync(conn,tx,actor,form,ct);
        await tx.CommitAsync(ct);
        return id;
    }
    private static async Task<int> InsertOptionAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,FreshOptionCreateForm form,CancellationToken ct,bool allowActive=false)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        var name=RequiredName(form.Name);var ar=RequiredName(form.NameAr);
        var hex=string.IsNullOrWhiteSpace(form.HexCode)?null:form.HexCode.Trim().ToUpperInvariant();
        if(hex is not null&&(form.OptionType!=2||!Regex.IsMatch(hex,@"\A#[0-9A-F]{6}\z")))throw new ArgumentException("Invalid colour code.");
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCreateDraftOption",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",form.ProductId);cmd.Parameters.Add("@type",SqlDbType.TinyInt).Value=form.OptionType;
            if(allowActive)cmd.Parameters.Add("@allowActive",SqlDbType.Bit).Value=true;
            Param(cmd,"@name",SqlDbType.NVarChar,100,name);Param(cmd,"@ar",SqlDbType.NVarChar,100,ar);Param(cmd,"@hex",SqlDbType.Char,7,hex);
            cmd.Parameters.Add("@display",SqlDbType.SmallInt).Value=form.DisplayOrder;
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await AuditCreate(conn,tx,actor,id,114,7,"Option.DraftCreate",JsonSerializer.Serialize(new {form.ProductId,form.OptionType,Name=name,NameAr=ar,HexCode=hex,form.DisplayOrder}),ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627){throw new FreshCatalogueDuplicateException();}
        catch(SqlException ex) when(ex.Number==52331){throw new ArgumentException("Invalid or active product.");}
    }
}
