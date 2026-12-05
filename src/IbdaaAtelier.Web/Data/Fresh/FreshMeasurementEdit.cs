using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshMeasurementEditForm
{
    [Range(1,int.MaxValue)] public int ProductId {get;set;}
    [Range(1,int.MaxValue)] public int MeasurementId {get;set;}
    [Required,StringLength(64,MinimumLength=64)] public string Version {get;set;}="";
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,StringLength(100)] public string NameAr {get;set;}="";
    [Range(typeof(decimal),"0","9999999.99")] public decimal? MinValue {get;set;}
    [Range(typeof(decimal),"0","9999999.99")] public decimal? MaxValue {get;set;}
    public bool IsRequired {get;set;}
    [Range(0,32767)] public short DisplayOrder {get;set;}
}
public sealed record FreshMeasurementEditPage(FreshMeasurementEditForm Form,string Code,byte InputType,string? Unit,bool CategoryScope,string ScopeName,bool ReadOnly);
public sealed partial class FreshProductService
{
    public async Task<FreshMeasurementEditPage?> MeasurementEditAsync(FreshAuthIdentity actor,int productId,int measurementId,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT m.FieldCode,m.InputType,m.Unit,m.CategoryId,m.Name,m.NameAr,m.MinValue,m.MaxValue,m.IsRequired,m.DisplayOrder,
                CONVERT(varchar(64),HASHBYTES('SHA2_256',j.Snapshot),2),
                CASE WHEN m.CategoryId IS NOT NULL THEN c.Name ELSE p.Name END,
                CAST(CASE WHEN p.IsActive=1 OR m.IsActive=1 OR (m.CategoryId IS NOT NULL AND
                  (c.IsActive=1 OR EXISTS(SELECT 1 FROM dbo.Products p2 WHERE p2.CategoryId=c.CategoryId AND p2.IsActive=1))) THEN 1 ELSE 0 END AS bit)
            FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId
            JOIN dbo.MeasurementDefinitions m ON m.MeasurementId=@measurement AND
                (m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId))
            CROSS APPLY (SELECT m.Name,m.NameAr,m.MinValue,m.MaxValue,m.IsRequired,m.DisplayOrder
                FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES) j(Snapshot)
            WHERE p.ProductId=@product;
            """,conn,tx);
        Id(cmd,"@product",productId);Id(cmd,"@measurement",measurementId);
        FreshMeasurementEditPage? page=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            if(await rd.ReadAsync(ct))
                page=new(new(){ProductId=productId,MeasurementId=measurementId,Version=rd.GetString(10),Name=rd.GetString(4),NameAr=rd.GetString(5),
                    MinValue=rd.IsDBNull(6)?null:rd.GetDecimal(6),MaxValue=rd.IsDBNull(7)?null:rd.GetDecimal(7),IsRequired=rd.GetBoolean(8),DisplayOrder=rd.GetInt16(9)},
                    rd.GetString(0),rd.GetByte(1),rd.IsDBNull(2)?null:rd.GetString(2),!rd.IsDBNull(3),rd.GetString(11),rd.GetBoolean(12));
        await tx.CommitAsync(ct);
        return page;
    }
    public async Task EditMeasurementAsync(FreshAuthIdentity actor,FreshMeasurementEditForm form,CancellationToken ct)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        byte[] expected;
        try{expected=Convert.FromHexString(form.Version);}catch(FormatException){throw new ArgumentException("Invalid version.");}
        if(expected.Length!=32||form.MinValue>form.MaxValue||
            (form.MinValue is decimal min&&decimal.Round(min,2)!=min)||
            (form.MaxValue is decimal max&&decimal.Round(max,2)!=max))throw new ArgumentException("Invalid limits.");
        var name=RequiredName(form.Name);var ar=RequiredName(form.NameAr);
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshEditDraftMeasurement",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",form.ProductId);Id(cmd,"@measurement",form.MeasurementId);
            cmd.Parameters.Add("@expected",SqlDbType.Binary,32).Value=expected;
            Param(cmd,"@name",SqlDbType.NVarChar,100,name);Param(cmd,"@ar",SqlDbType.NVarChar,100,ar);
            MeasureDecimal(cmd,"@min",form.MinValue);MeasureDecimal(cmd,"@max",form.MaxValue);
            cmd.Parameters.Add("@required",SqlDbType.Bit).Value=form.IsRequired;
            cmd.Parameters.Add("@display",SqlDbType.SmallInt).Value=form.DisplayOrder;
            string? old=null;string? updated=null;
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Missing edit result.");
                if(rd.GetBoolean(0)){old=rd.GetString(1);updated=rd.GetString(2);}
            }
            if(old is not null&&updated is not null)
            {
                using var before=JsonDocument.Parse(old);using var after=JsonDocument.Parse(updated);
                await AuditCreate(conn,tx,actor,form.MeasurementId,116,6,"Measurement.DraftUpdate",
                    JsonSerializer.Serialize(new {form.ProductId,Old=before.RootElement,New=after.RootElement}),ct);
            }
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52370){throw new ArgumentException("Invalid, active or historical measurement, or chart limits conflict.");}
        catch(SqlException ex) when(ex.Number==52371){throw new FreshProductConflictException();}
    }
}
