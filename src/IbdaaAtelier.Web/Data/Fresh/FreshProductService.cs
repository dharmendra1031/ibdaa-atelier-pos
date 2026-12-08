using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshProductRow(int Id,string Code,string Name,string NameAr,string Category,byte Type,decimal Price,decimal? Discount,bool Active);
public sealed record FreshProductPage(string Search,IReadOnlyList<FreshProductRow> Rows,int? Before,byte? Type=null,bool? Active=null);
public sealed record FreshCatalogueField(int Id,string Name,string NameAr,string? Unit,byte InputType,bool Required,bool Active,bool CategoryScope);
public sealed record FreshCatalogueOption(byte Type,string Name,string NameAr,bool Active);
public sealed class FreshProductEditForm
{
    [Range(1,int.MaxValue)] public int ProductId {get;set;}
    [Required,StringLength(24)] public string Version {get;set;}="";
    [Required,StringLength(150)] public string Name {get;set;}="";
    [Required,StringLength(150)] public string NameAr {get;set;}="";
    [Range(typeof(decimal),"0.001","999999999999999.999")] public decimal RegularPrice {get;set;}
    [Range(typeof(decimal),"0.001","999999999999999.999")] public decimal? DiscountPrice {get;set;}
    public bool ChangeDuration {get;set;}
    [Range(1,32767)] public short? EstimatedMinutes {get;set;}
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever] public List<FreshMeasurementCreateForm> Measurements {get;set;}=[];
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever] public List<FreshOptionCreateForm> Options {get;set;}=[];
}
public sealed record FreshProductDetail(FreshProductRow Product,FreshProductEditForm Form,IReadOnlyList<FreshCatalogueOption> Options,IReadOnlyList<FreshCatalogueField> Fields,int ImageCount,int ChartCount,string? Guide);
public sealed class FreshProductConflictException:Exception { }
public sealed partial class FreshProductService
{
    private readonly string cs;
    public FreshProductService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanManage(FreshAuthIdentity a)=>
        (a.Role is FreshRole.Owner or FreshRole.Admin) && FreshAuthorization.Can(a,FreshPermission.ManageCatalog);
    private static async Task Check(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!CanManage(actor))throw new UnauthorizedAccessException();
        await using var cmd=new SqlCommand("""
            SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=actor.UserId;
        await using var rd=await cmd.ExecuteReaderAsync(ct);
        if(!await rd.ReadAsync(ct)||!rd.GetBoolean(5)||(!rd.IsDBNull(6)&&rd.GetDateTime(6)>DateTime.UtcNow)||
            new FreshAuthIdentity(actor.UserId,rd.GetString(0),(FreshRole)rd.GetByte(1),(FreshPermission)rd.GetInt64(2),
                (FreshPermission)rd.GetInt64(3),rd.GetInt32(4))!=actor)throw new UnauthorizedAccessException();
    }
    private static FreshProductRow Row(SqlDataReader rd)=>new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),
        rd.GetString(4),rd.GetByte(5),rd.GetDecimal(6),rd.IsDBNull(7)?null:rd.GetDecimal(7),rd.GetBoolean(8));
    private static void Id(SqlCommand cmd,string name,int? id)=>cmd.Parameters.Add(name,SqlDbType.Int).Value=(object?)id??DBNull.Value;
    public async Task<FreshProductPage> SearchAsync(FreshAuthIdentity actor,string? search,int? before,CancellationToken ct,byte? type=null,bool? active=null)
    {
        search=search?.Trim()??"";
        if(search.Length>100||before is <=0||type is <1 or >3)throw new ArgumentException("Invalid search.");
        var pattern=search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT TOP(26) p.ProductId,p.ProductCode,p.Name,p.NameAr,c.Name,p.ProductType,p.RegularPrice,p.DiscountPrice,p.IsActive
            FROM dbo.Products p JOIN dbo.Categories c ON p.CategoryId=c.CategoryId AND p.CategoryType=c.CategoryType
            WHERE (@before IS NULL OR p.ProductId<@before) AND
                (@type IS NULL OR p.ProductType=@type) AND (@active IS NULL OR p.IsActive=@active) AND
                (p.ProductCode LIKE @pattern ESCAPE '~' OR p.Name LIKE @pattern ESCAPE '~' OR p.NameAr LIKE @pattern ESCAPE '~')
            ORDER BY p.ProductId DESC;
            """,conn,tx);
        Id(cmd,"@before",before);cmd.Parameters.Add("@pattern",SqlDbType.NVarChar,201).Value=pattern;
        cmd.Parameters.Add("@type",SqlDbType.TinyInt).Value=(object?)type??DBNull.Value;
        cmd.Parameters.Add("@active",SqlDbType.Bit).Value=(object?)active??DBNull.Value;
        var rows=new List<FreshProductRow>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            while(await rd.ReadAsync(ct))rows.Add(Row(rd));
        await tx.CommitAsync(ct);
        var page=rows.Take(25).ToList();
        return new(search,page,rows.Count>25?page[^1].Id:null,type,active);
    }
    public async Task<FreshProductDetail?> DetailAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        FreshProductRow row;FreshProductEditForm form;int category;string? guide;
        await using(var cmd=new SqlCommand("""
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,c.Name,p.ProductType,p.RegularPrice,p.DiscountPrice,p.IsActive,
                p.RowVersion,p.CategoryId,g.Name,p.EstimatedMinutes
            FROM dbo.Products p JOIN dbo.Categories c ON p.CategoryId=c.CategoryId AND p.CategoryType=c.CategoryType
            LEFT JOIN dbo.SizeGuides g ON g.SizeGuideId=p.SizeGuideId WHERE p.ProductId=@id;
            """,conn,tx))
        {
            Id(cmd,"@id",id);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            row=Row(rd);category=rd.GetInt32(10);guide=rd.IsDBNull(11)?null:rd.GetString(11);
            form=new(){ProductId=id,Name=row.Name,NameAr=row.NameAr,RegularPrice=row.Price,DiscountPrice=row.Discount,Version=Convert.ToBase64String((byte[])rd.GetValue(9)),ChangeDuration=row.Type is 2 or 3,EstimatedMinutes=rd.IsDBNull(12)?null:rd.GetInt16(12)};
        }
        var options=new List<FreshCatalogueOption>();var fields=new List<FreshCatalogueField>();
        await using(var cmd=new SqlCommand("""
            SELECT TOP(201) OptionType,Name,NameAr,IsActive FROM dbo.ProductOptions
            WHERE ProductId=@id ORDER BY OptionType,DisplayOrder,OptionId;
            """,conn,tx))
        {
            Id(cmd,"@id",id);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))options.Add(new(rd.GetByte(0),rd.GetString(1),rd.GetString(2),rd.GetBoolean(3)));
        }
        await using(var cmd=new SqlCommand("""
            SELECT TOP(201) MeasurementId,Name,NameAr,Unit,InputType,IsRequired,IsActive,CategoryId FROM dbo.MeasurementDefinitions
            WHERE ProductId=@id OR (ProductId IS NULL AND CategoryId=@category)
            ORDER BY DisplayOrder,MeasurementId;
            """,conn,tx))
        {
            Id(cmd,"@id",id);Id(cmd,"@category",category);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetByte(4),rd.GetBoolean(5),rd.GetBoolean(6),!rd.IsDBNull(7)));
        }
        int images,charts;
        await using(var cmd=new SqlCommand("""
            SELECT (SELECT COUNT(*) FROM dbo.ProductImages WHERE ProductId=@id),
                   (SELECT COUNT(*) FROM dbo.SizeChartValues WHERE ProductId=@id);
            """,conn,tx))
        {
            Id(cmd,"@id",id);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            await rd.ReadAsync(ct);images=rd.GetInt32(0);charts=rd.GetInt32(1);
        }
        await tx.CommitAsync(ct);
        return new(row,form,options,fields,images,charts,guide);
    }
    public async Task<bool> UpdateProductAsync(FreshAuthIdentity actor,FreshProductEditForm form,CancellationToken ct,IReadOnlyList<(byte[] Content,string Extension)>? images=null,string? imageDirectory=null)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        byte[] version;
        try{version=Convert.FromBase64String(form.Version);}catch(FormatException){throw new ArgumentException("Invalid version.");}
        if(version.Length!=8)throw new ArgumentException("Invalid version.");
        var name=form.Name.Trim();var nameAr=form.NameAr.Trim();
        if(name.Length==0||nameAr.Length==0||form.RegularPrice<=0||decimal.Round(form.RegularPrice,3)!=form.RegularPrice||
            (form.DiscountPrice is decimal discount && (discount<=0||discount>=form.RegularPrice||decimal.Round(discount,3)!=discount)))
            throw new ArgumentException("Use valid names and KWD prices with at most three decimal places; discount must be lower than regular price.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        bool active;byte type;short? oldMinutes;
        await using(var state=new SqlCommand("SELECT IsActive,ProductType,EstimatedMinutes FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@id AND RowVersion=@version",conn,tx))
        {
            Id(state,"@id",form.ProductId);state.Parameters.Add("@version",SqlDbType.Binary,8).Value=version;
            await using var reader=await state.ExecuteReaderAsync(ct);
            if(!await reader.ReadAsync(ct))throw new FreshProductConflictException();
            active=reader.GetBoolean(0);type=reader.GetByte(1);oldMinutes=reader.IsDBNull(2)?null:reader.GetInt16(2);
        }
        if(form.Measurements.Count>200||form.Options.Count>200||type==1&&form.Measurements.Count>0||type==3&&form.Options.Count>0)
            throw new ArgumentException("Invalid product configuration.");
        var changeDuration=form.ChangeDuration&&form.EstimatedMinutes!=oldMinutes;
        if(changeDuration&&(type==1||active&&form.EstimatedMinutes is null))throw new ArgumentException("Enter a valid production time for tailoring or alteration products.");
        await using var cmd=new SqlCommand("""
            UPDATE dbo.Products SET Name=@name,NameAr=@ar,RegularPrice=@price,DiscountPrice=@discount
            WHERE ProductId=@id AND RowVersion=@version;
            """,conn,tx);
        Id(cmd,"@id",form.ProductId);
        cmd.Parameters.Add("@name",SqlDbType.NVarChar,150).Value=name;
        cmd.Parameters.Add("@ar",SqlDbType.NVarChar,150).Value=nameAr;
        cmd.Parameters.Add("@version",SqlDbType.Binary,8).Value=version;
        var price=cmd.Parameters.Add("@price",SqlDbType.Decimal);price.Precision=18;price.Scale=3;price.Value=form.RegularPrice;
        var sale=cmd.Parameters.Add("@discount",SqlDbType.Decimal);sale.Precision=18;sale.Scale=3;sale.Value=(object?)form.DiscountPrice??DBNull.Value;
        if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new FreshProductConflictException();
        if(changeDuration)
        {
            try
            {
                await using var duration=new SqlCommand("dbo.FreshEditProductDuration",conn,tx){CommandType=CommandType.StoredProcedure};
                Id(duration,"@actor",actor.UserId);Id(duration,"@authVersion",actor.AuthVersion);Id(duration,"@product",form.ProductId);
                duration.Parameters.Add("@minutes",SqlDbType.SmallInt).Value=(object?)form.EstimatedMinutes??DBNull.Value;
                await duration.ExecuteNonQueryAsync(ct);
            }
            catch(SqlException ex) when(ex.Number==52380){throw new ArgumentException("Invalid production time for this product.");}
            catch(SqlException ex) when(ex.Number==52382){throw new UnauthorizedAccessException();}
        }
        await using var audit=new SqlCommand("""
            INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
            VALUES(@actor,110,4,@id,@remark,@changes);
            """,conn,tx);
        Id(audit,"@actor",actor.UserId);audit.Parameters.Add("@id",SqlDbType.BigInt).Value=form.ProductId;
        audit.Parameters.Add("@remark",SqlDbType.NVarChar,200).Value=active?"Product.ActiveUpdate":"Product.DraftUpdate";
        audit.Parameters.Add("@changes",SqlDbType.NVarChar,4000).Value=JsonSerializer.Serialize(new {Name=name,NameAr=nameAr,form.RegularPrice,form.DiscountPrice,Active=active,EstimatedMinutes=changeDuration?form.EstimatedMinutes:oldMinutes});
        await audit.ExecuteNonQueryAsync(ct);
        var imagePaths=new List<string>();bool commitAttempted=false;
        try
        {
            foreach(var field in form.Measurements)
            {
                field.ScopeId=form.ProductId;field.CategoryScope=false;
                await InsertMeasurementAsync(conn,tx,actor,field,ct,true);
            }
            foreach(var option in form.Options)
            {
                option.ProductId=form.ProductId;
                await InsertOptionAsync(conn,tx,actor,option,ct,true);
            }
            if(images is not null)
                foreach(var image in images)
                    imagePaths.Add(await InsertProductImageAsync(conn,tx,actor,form.ProductId,image.Content,image.Extension,imageDirectory,ct));
            commitAttempted=true;await tx.CommitAsync(ct);return true;
        }
        finally{if(!commitAttempted)foreach(var path in imagePaths)File.Delete(path);}
    }

    private static FreshCategoryRow CategoryRow(SqlDataReader rd)=>new(rd.GetInt32(0),rd.IsDBNull(1)?null:rd.GetInt32(1),rd.GetByte(2),
        rd.GetString(3),rd.GetString(4),rd.IsDBNull(5)?null:rd.GetString(5),rd.GetBoolean(6));
    public async Task<FreshCategoryPage> CategoriesAsync(FreshAuthIdentity actor,int? before,CancellationToken ct,string? search=null)
    {
        search=search?.Trim()??"";
        if(search.Length>100||before is <=0)throw new ArgumentException("Invalid search.");
        var pattern="%"+search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT TOP(26) c.CategoryId,c.ParentCategoryId,c.CategoryType,c.Name,c.NameAr,p.Name,c.IsActive
            FROM dbo.Categories c LEFT JOIN dbo.Categories p ON p.CategoryId=c.ParentCategoryId
            WHERE (@before IS NULL OR c.CategoryId<@before) AND
                (c.Name LIKE @pattern ESCAPE '~' OR c.NameAr LIKE @pattern ESCAPE '~') ORDER BY c.CategoryId DESC;
            """,conn,tx);
        Id(cmd,"@before",before);cmd.Parameters.Add("@pattern",SqlDbType.NVarChar,202).Value=pattern;
        var rows=new List<FreshCategoryRow>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            while(await rd.ReadAsync(ct))rows.Add(CategoryRow(rd));
        await tx.CommitAsync(ct);
        var page=rows.Take(25).ToList();
        return new(page,rows.Count>25?page[^1].Id:null,search);
    }
    public async Task<IReadOnlyList<FreshCategoryRow>> ProductCategoriesAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT c.CategoryId,c.ParentCategoryId,c.CategoryType,c.Name,c.NameAr,p.Name,c.IsActive
            FROM dbo.Categories c LEFT JOIN dbo.Categories p ON p.CategoryId=c.ParentCategoryId
            ORDER BY c.Name,c.CategoryId;
            """,conn,tx);
        var rows=new List<FreshCategoryRow>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            while(await rd.ReadAsync(ct))rows.Add(CategoryRow(rd));
        await tx.CommitAsync(ct);return rows;
    }
    public async Task<FreshCategoryRow?> CategoryAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT c.CategoryId,c.ParentCategoryId,c.CategoryType,c.Name,c.NameAr,p.Name,c.IsActive
            FROM dbo.Categories c LEFT JOIN dbo.Categories p ON p.CategoryId=c.ParentCategoryId
            WHERE c.CategoryId=@id;
            """,conn,tx);
        Id(cmd,"@id",id);
        FreshCategoryRow? row=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            if(await rd.ReadAsync(ct))row=CategoryRow(rd);
        await tx.CommitAsync(ct);
        return row;
    }
    private static string RequiredName(string name)
    {
        name=name.Trim();
        return name.Length>0?name:throw new ArgumentException("Name is required.");
    }
    private static void DecimalParam(SqlCommand cmd,string name,decimal? value)
    {
        var p=cmd.Parameters.Add(name,SqlDbType.Decimal);p.Precision=18;p.Scale=3;p.Value=(object?)value??DBNull.Value;
    }
    private static async Task AuditCreate(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,int id,short ev,byte entity,string remark,string json,CancellationToken ct)
    {
        await using var cmd=new SqlCommand("""
            INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
            VALUES(@actor,@event,@entity,@id,@remarks,@changes);
            """,conn,tx);
        Id(cmd,"@actor",actor.UserId);
        cmd.Parameters.Add("@event",SqlDbType.SmallInt).Value=ev;
        cmd.Parameters.Add("@entity",SqlDbType.TinyInt).Value=entity;
        cmd.Parameters.Add("@id",SqlDbType.BigInt).Value=id;
        cmd.Parameters.Add("@remarks",SqlDbType.NVarChar,100).Value=remark;
        cmd.Parameters.Add("@changes",SqlDbType.NVarChar,4000).Value=json;
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task EditDraftCategoryAsync(FreshAuthIdentity actor,FreshCategoryEditForm form,CancellationToken ct)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        var name=RequiredName(form.Name);var ar=RequiredName(form.NameAr);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await Check(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshEditDraftCategory",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@authVersion",actor.AuthVersion);Id(cmd,"@category",form.CategoryId);
            cmd.Parameters.Add("@oldName",SqlDbType.NVarChar,100).Value=form.OriginalName;
            cmd.Parameters.Add("@oldAr",SqlDbType.NVarChar,100).Value=form.OriginalNameAr;
            cmd.Parameters.Add("@name",SqlDbType.NVarChar,100).Value=name;
            cmd.Parameters.Add("@ar",SqlDbType.NVarChar,100).Value=ar;
            await cmd.ExecuteNonQueryAsync(ct);
            await AuditCreate(conn,tx,actor,form.CategoryId,110,5,"Category.DraftUpdate",JsonSerializer.Serialize(new{Name=name,NameAr=ar}),ct);
            await SaveCategoryMeasurementsAsync(conn,tx,actor,form.CategoryId,form.Measurements,ct);
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52381){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==52382){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 2601 or 2627){throw new FreshCatalogueDuplicateException();}
    }
    public async Task<int> CreateCategoryAsync(FreshAuthIdentity actor,FreshCategoryCreateForm form,CancellationToken ct)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        var name=RequiredName(form.Name);var ar=RequiredName(form.NameAr);
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCreateDraftCategory",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@parent",form.ParentId);
            cmd.Parameters.Add("@type",SqlDbType.TinyInt).Value=form.CategoryType;
            cmd.Parameters.Add("@name",SqlDbType.NVarChar,100).Value=name;
            cmd.Parameters.Add("@ar",SqlDbType.NVarChar,100).Value=ar;
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await AuditCreate(conn,tx,actor,id,111,5,"Category.DraftCreate",JsonSerializer.Serialize(new {Name=name,NameAr=ar,form.ParentId,form.CategoryType}),ct);
            await SaveCategoryMeasurementsAsync(conn,tx,actor,id,form.Measurements,ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627){throw new FreshCatalogueDuplicateException();}
        catch(SqlException ex) when(ex.Number==52320){throw new ArgumentException("Parent category is invalid or has a different type.");}
    }
    private static async Task SaveCategoryMeasurementsAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,int categoryId,IReadOnlyList<FreshMeasurementCreateForm> fields,CancellationToken ct)
    {
        if(fields.Count>200)throw new ArgumentException("Too many measurements.");
        foreach(var field in fields)
        {
            field.ScopeId=categoryId;field.CategoryScope=true;
            await InsertMeasurementAsync(conn,tx,actor,field,ct);
        }
    }
    public async Task<IReadOnlyList<FreshCatalogueField>> CategoryMeasurementsAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);await Check(conn,tx,actor,ct);
        var fields=new List<FreshCatalogueField>();
        await using(var cmd=new SqlCommand("""
            SELECT TOP(201) MeasurementId,Name,NameAr,Unit,InputType,IsRequired,IsActive
            FROM dbo.MeasurementDefinitions WHERE CategoryId=@id AND ProductId IS NULL ORDER BY DisplayOrder,MeasurementId;
            """,conn,tx))
        {
            Id(cmd,"@id",id);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetByte(4),rd.GetBoolean(5),rd.GetBoolean(6),true));
        }
        await tx.CommitAsync(ct);return fields;
    }
    public async Task<int> CreateProductAsync(FreshAuthIdentity actor,FreshProductCreateForm form,CancellationToken ct,IReadOnlyList<(byte[] Content,string Extension)>? images=null,string? imageDirectory=null)
    {
        Validator.ValidateObject(form,new ValidationContext(form),true);
        if(form.Measurements.Count>200||form.Options.Count>200||form.ProductType==1&&form.Measurements.Count>0)throw new ArgumentException("Invalid product configuration.");
        var code=form.ProductCode.Trim().ToUpperInvariant();
        if(!System.Text.RegularExpressions.Regex.IsMatch(code,@"\A[A-Z0-9][A-Z0-9_-]{0,19}\z"))
            throw new ArgumentException("Invalid product code.");
        var name=RequiredName(form.Name);var ar=RequiredName(form.NameAr);
        if(form.RegularPrice<=0||decimal.Round(form.RegularPrice,3)!=form.RegularPrice||
            (form.DiscountPrice is decimal discount&&(discount<=0||discount>=form.RegularPrice||decimal.Round(discount,3)!=discount)))
            throw new ArgumentException("Invalid KWD prices.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        var imagePaths=new List<string>();bool commitAttempted=false;
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCreateDraftProduct",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@category",form.CategoryId);
            cmd.Parameters.Add("@type",SqlDbType.TinyInt).Value=form.ProductType;
            cmd.Parameters.Add("@code",SqlDbType.VarChar,20).Value=code;
            cmd.Parameters.Add("@name",SqlDbType.NVarChar,150).Value=name;
            cmd.Parameters.Add("@ar",SqlDbType.NVarChar,150).Value=ar;
            DecimalParam(cmd,"@price",form.RegularPrice);DecimalParam(cmd,"@discount",form.DiscountPrice);
            cmd.Parameters.Add("@minutes",SqlDbType.SmallInt).Value=(object?)form.EstimatedMinutes??DBNull.Value;
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await AuditCreate(conn,tx,actor,id,112,4,"Product.Create",JsonSerializer.Serialize(new {Code=code,Name=name,NameAr=ar,form.CategoryId,form.ProductType,form.RegularPrice,form.DiscountPrice,form.EstimatedMinutes}),ct);
            foreach(var field in form.Measurements)
            {
                field.ScopeId=id;field.CategoryScope=false;
                await InsertMeasurementAsync(conn,tx,actor,field,ct);
            }
            foreach(var option in form.Options)
            {
                option.ProductId=id;
                await InsertOptionAsync(conn,tx,actor,option,ct);
            }
            if(images is not null)
                foreach(var image in images)
                    imagePaths.Add(await InsertProductImageAsync(conn,tx,actor,id,image.Content,image.Extension,imageDirectory,ct));
            if(form.Active)
            {
                await using var activate=new SqlCommand("dbo.FreshActivateProduct",conn,tx){CommandType=CommandType.StoredProcedure};
                Id(activate,"@product",id);Id(activate,"@actor",actor.UserId);Id(activate,"@version",actor.AuthVersion);
                activate.Parameters.Add("@confirmed",SqlDbType.Bit).Value=true;
                await activate.ExecuteScalarAsync(ct);
            }
            commitAttempted=true;await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627){throw new FreshCatalogueDuplicateException();}
        catch(SqlException ex) when(ex.Number==52321){throw new ArgumentException("Product type does not match the selected category.");}
        catch(SqlException ex) when(ex.Number==52411){throw new ArgumentException("Check required measurements and production duration.");}
        catch(SqlException ex) when(ex.Number==52412){throw new UnauthorizedAccessException();}
        finally{if(!commitAttempted)foreach(var path in imagePaths)File.Delete(path);}
    }
}
