using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshChartSize(int Id,string Name,string NameAr);
public sealed record FreshChartField(int Id,string Code,string Name,string NameAr,string Unit,decimal? Min,decimal? Max,decimal? Value);
public sealed record FreshChartPage(int ProductId,string Name,string NameAr,bool Active,IReadOnlyList<FreshChartSize> Sizes,int? SizeId,IReadOnlyList<FreshChartField> Fields);
public sealed class FreshChartForm
{
    [Range(1,int.MaxValue)] public int ProductId {get;set;}
    [Range(1,int.MaxValue)] public int SizeId {get;set;}
    [Range(1,int.MaxValue)] public int MeasurementId {get;set;}
    [Range(typeof(decimal),"0.01","9999999.99")] public decimal Value {get;set;}
    [Range(typeof(decimal),"0.01","9999999.99")] public decimal? ExpectedValue {get;set;}
}
public sealed partial class FreshProductService
{
    public async Task<FreshChartPage?> ChartAsync(FreshAuthIdentity actor,int productId,int? sizeId,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        string name,ar;bool active;int category;
        await using(var cmd=new SqlCommand("SELECT Name,NameAr,IsActive,CategoryId FROM dbo.Products WHERE ProductId=@id",conn,tx))
        {
            Id(cmd,"@id",productId);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            name=rd.GetString(0);ar=rd.GetString(1);active=rd.GetBoolean(2);category=rd.GetInt32(3);
        }
        var sizes=new List<FreshChartSize>();
        await using(var cmd=new SqlCommand("""
            SELECT TOP(201) OptionId,Name,NameAr FROM dbo.ProductOptions WHERE ProductId=@id AND OptionType=1
            ORDER BY DisplayOrder,OptionId;
            """,conn,tx))
        {
            Id(cmd,"@id",productId);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))sizes.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2)));
        }
        if(sizes.Count>200)throw new ArgumentException("Size chart exceeds review limit.");
        sizeId??=sizes.Count>0?sizes[0].Id:null;
        if(sizeId.HasValue&&!sizes.Any(s=>s.Id==sizeId.Value))throw new ArgumentException("Invalid size.");
        var fields=new List<FreshChartField>();
        if(sizeId.HasValue)
        {
            await using var cmd=new SqlCommand("""
                SELECT TOP(201) m.MeasurementId,m.FieldCode,m.Name,m.NameAr,m.Unit,m.MinValue,m.MaxValue,v.Value
                FROM dbo.MeasurementDefinitions m
                LEFT JOIN dbo.SizeChartValues v ON v.MeasurementId=m.MeasurementId AND v.SizeOptionId=@size AND v.ProductId=@id
                WHERE m.InputType=1 AND (m.ProductId=@id OR (m.ProductId IS NULL AND m.CategoryId=@category))
                ORDER BY m.DisplayOrder,m.MeasurementId;
                """,conn,tx);
            Id(cmd,"@id",productId);Id(cmd,"@size",sizeId);Id(cmd,"@category",category);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),
                rd.IsDBNull(5)?null:rd.GetDecimal(5),rd.IsDBNull(6)?null:rd.GetDecimal(6),rd.IsDBNull(7)?null:rd.GetDecimal(7)));
        }
        if(fields.Count>200)throw new ArgumentException("Measurement chart exceeds review limit.");
        await tx.CommitAsync(ct);
        return new(productId,name,ar,active,sizes,sizeId,fields);
    }
    public async Task SaveChartAsync(FreshAuthIdentity actor,FreshChartForm form,CancellationToken ct)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        if(decimal.Round(form.Value,2)!=form.Value||(form.ExpectedValue is decimal old&&decimal.Round(old,2)!=old))
            throw new ArgumentException("Use at most two decimal places.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshSaveDraftChartValue",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",form.ProductId);Id(cmd,"@size",form.SizeId);Id(cmd,"@measurement",form.MeasurementId);
            MeasureDecimal(cmd,"@value",form.Value);MeasureDecimal(cmd,"@expected",form.ExpectedValue);
            var changed=(int)(await cmd.ExecuteScalarAsync(ct))!;
            if(changed==1)
                await AuditCreate(conn,tx,actor,form.ProductId,115,4,"Product.SizeChartChange",JsonSerializer.Serialize(new {form.SizeId,form.MeasurementId,OldValue=form.ExpectedValue,NewValue=form.Value}),ct);
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52350){throw new ArgumentException("Invalid chart scope or value.");}
        catch(SqlException ex) when(ex.Number==52351){throw new FreshProductConflictException();}
    }
}
