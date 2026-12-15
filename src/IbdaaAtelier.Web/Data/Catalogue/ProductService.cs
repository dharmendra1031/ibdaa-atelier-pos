using System.Data;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Catalogue;

public sealed record CatalogueProductRow(int Id,int CategoryId,string Category,string Code,string Name,string NameAr,
    byte Type,decimal Price,decimal? Discount,bool IsActive);
public sealed record CatalogueProductPage(IReadOnlyList<CatalogueProductRow> Rows,int? Before)
{
    public IReadOnlyList<CatalogueCategoryChoice> Categories {get;init;}=[];
}
public sealed record CatalogueOption(int? Id,string Name,string NameAr,string? HexCode,int DisplayOrder,bool IsActive);
public sealed record CatalogueChartCell(int SizeIndex,int MeasurementIndex,decimal Value);
public sealed record CatalogueImage(int Id,string Path,int DisplayOrder,bool IsPrimary,bool IsActive);
public sealed record CatalogueProductForm(int? Id,byte[]? Version,int CategoryId,string Code,string Name,string NameAr,
    string? Description,string? DescriptionAr,byte Type,decimal Price,decimal? Discount,int? ProductionMinutes,
    bool RequireSize,bool RequireColour,bool IsActive,IReadOnlyList<CatalogueOption> Sizes,IReadOnlyList<CatalogueOption> Colours,
    IReadOnlyList<CatalogueMeasurement> Measurements,IReadOnlyList<CatalogueChartCell> Chart,IReadOnlyList<CatalogueImage> Images);

// V2 only; no legacy table or service dependency. Do not register before database cutover.
// New photo paths are supplied only by the server-side image storage workflow, never by HTTP form binding.
public sealed class ProductService
{
    private readonly string connectionString;
    public ProductService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        this.connectionString=connectionString;
    }

    public async Task<CatalogueProductPage> ListAsync(FreshAuthIdentity actor,string? search,int? before,int? categoryId,
        byte? type,bool? active,CancellationToken ct)
    {
        search=search?.Trim()??"";
        if(search.Length>100||before is <=0||categoryId is <=0||type is <1 or >2)
            throw new ArgumentException("Invalid search.");
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT TOP(26) p.ProductId,p.CategoryId,c.Name,p.ProductCode,p.Name,p.NameAr,p.ProductType,
                           p.RegularPrice,p.DiscountPrice,p.IsActive
            FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId
            WHERE p.ProductType IN(1,2) AND (@before IS NULL OR p.ProductId<@before)
              AND (@category IS NULL OR p.CategoryId=@category)
              AND (@type IS NULL OR p.ProductType=@type)
              AND (@active IS NULL OR p.IsActive=@active)
              AND (p.ProductCode LIKE @search ESCAPE '~' OR p.Name LIKE @search ESCAPE '~' OR p.NameAr LIKE @search ESCAPE '~')
            ORDER BY p.ProductId DESC;
            SELECT CategoryId,Name,NameAr,IsActive FROM dbo.Categories ORDER BY DisplayOrder,CategoryId;
            """,conn,tx);
        CatalogueSql.Add(cmd,"@before",SqlDbType.Int,before);
        CatalogueSql.Add(cmd,"@category",SqlDbType.Int,categoryId);
        CatalogueSql.Add(cmd,"@type",SqlDbType.TinyInt,type);
        CatalogueSql.Add(cmd,"@active",SqlDbType.Bit,active);
        CatalogueSql.Add(cmd,"@search",SqlDbType.NVarChar,
            search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%",201);
        var rows=new List<CatalogueProductRow>();
        var categories=new List<CatalogueCategoryChoice>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
        {
            while(await rd.ReadAsync(ct))
                rows.Add(new(rd.GetInt32(0),rd.GetInt32(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetString(5),
                    rd.GetByte(6),rd.GetDecimal(7),rd.IsDBNull(8)?null:rd.GetDecimal(8),rd.GetBoolean(9)));
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))
                categories.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetBoolean(3)));
        }
        await tx.CommitAsync(ct);
        return new(rows.Take(25).ToArray(),rows.Count>25?rows[24].Id:null){Categories=categories};
    }

    public async Task<CatalogueProductForm?> GetAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        if(id<=0)throw new ArgumentException("Invalid product.");
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT RowVersion,CategoryId,ProductCode,Name,NameAr,Description,DescriptionAr,ProductType,RegularPrice,DiscountPrice,
                   ProductionMinutes,RequireSize,RequireColour,IsActive FROM dbo.Products WHERE ProductId=@id AND ProductType IN(1,2);
            SELECT s.SizeId,s.Name,s.NameAr,ps.DisplayOrder,ps.IsActive
            FROM dbo.ProductSizes ps JOIN dbo.Sizes s ON s.SizeId=ps.SizeId WHERE ps.ProductId=@id
            ORDER BY ps.DisplayOrder,s.SizeId;
            SELECT c.ColourId,c.Name,c.NameAr,c.HexCode,pc.DisplayOrder,pc.IsActive
            FROM dbo.ProductColours pc JOIN dbo.Colours c ON c.ColourId=pc.ColourId WHERE pc.ProductId=@id
            ORDER BY pc.DisplayOrder,c.ColourId;
            SELECT m.MeasurementId,m.MeasurementCode,m.Name,m.NameAr,m.InputType,p.Unit,p.MethodPolicy,p.MinValue,p.MaxValue,
                   p.IsRequired,p.ChoicesJson,p.DisplayOrder,p.IsActive
            FROM dbo.ProductMeasurements p JOIN dbo.Measurements m ON m.MeasurementId=p.MeasurementId
            WHERE p.ProductId=@id ORDER BY p.DisplayOrder,m.MeasurementId;
            SELECT SizeId,MeasurementId,Value FROM dbo.SizeChartValues WHERE ProductId=@id;
            SELECT ImageId,ImagePath,DisplayOrder,IsPrimary,IsActive FROM dbo.ProductImages WHERE ProductId=@id
            ORDER BY DisplayOrder,ImageId;
            """,conn,tx);
        CatalogueSql.Add(cmd,"@id",SqlDbType.Int,id);
        CatalogueProductForm? form=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
        {
            if(await rd.ReadAsync(ct))
            {
                var sizes=new List<CatalogueOption>();
                var colours=new List<CatalogueOption>();
                var fields=new List<CatalogueMeasurement>();
                var chart=new List<CatalogueChartCell>();
                var images=new List<CatalogueImage>();
                form=new(id,rd.GetFieldValue<byte[]>(0),rd.GetInt32(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),
                    rd.IsDBNull(5)?null:rd.GetString(5),rd.IsDBNull(6)?null:rd.GetString(6),rd.GetByte(7),rd.GetDecimal(8),
                    rd.IsDBNull(9)?null:rd.GetDecimal(9),rd.IsDBNull(10)?null:rd.GetInt32(10),
                    rd.GetBoolean(11),rd.GetBoolean(12),rd.GetBoolean(13),sizes,colours,fields,chart,images);
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))sizes.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),null,rd.GetInt32(3),rd.GetBoolean(4)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))colours.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetInt32(4),rd.GetBoolean(5)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),
                    rd.IsDBNull(5)?null:rd.GetString(5),rd.GetByte(6),rd.IsDBNull(7)?null:rd.GetDecimal(7),rd.IsDBNull(8)?null:rd.GetDecimal(8),
                    rd.GetBoolean(9),rd.IsDBNull(10)?null:rd.GetString(10),rd.GetInt32(11),rd.GetBoolean(12)));
                var sizeIndexes=sizes.Select((s,i)=>(s,i)).ToDictionary(x=>x.s.Id!.Value,x=>x.i);
                var fieldIndexes=fields.Select((f,i)=>(f,i)).ToDictionary(x=>x.f.MeasurementId!.Value,x=>x.i);
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))chart.Add(new(sizeIndexes[rd.GetInt32(0)],fieldIndexes[rd.GetInt32(1)],rd.GetDecimal(2)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))images.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetInt32(2),rd.GetBoolean(3),rd.GetBoolean(4)));
            }
        }
        await tx.CommitAsync(ct);
        return form;
    }

    public async Task<int> SaveAsync(FreshAuthIdentity actor,CatalogueProductForm form,
        IReadOnlyList<string> storedNewPhotoPaths,CancellationToken ct,int? newPrimaryPhotoIndex=null,IReadOnlyList<FreshMaterialRequirementInput>? materials=null)
    {
        Validate(form,storedNewPhotoPaths);
        if(materials is not null)
        {
            if(!FreshPurchaseService.CanManageRequirements(actor))throw new UnauthorizedAccessException();
            if(form.Type!=2)throw new ArgumentException("Material mapping is only available for tailoring products.");
        }
        if(newPrimaryPhotoIndex is int selected&&(selected<0||selected>=storedNewPhotoPaths.Count))
            throw new ArgumentException("Invalid primary photo selection.");
        await using var conn=new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await CatalogueSql.AuthorizeAsync(conn,tx,actor,ct);
            await using(var category=new SqlCommand("SELECT CategoryId FROM dbo.Categories WITH(HOLDLOCK) WHERE CategoryId=@category AND (IsActive=1 OR @active=0);",conn,tx))
            {
                CatalogueSql.Add(category,"@category",SqlDbType.Int,form.CategoryId);
                CatalogueSql.Add(category,"@active",SqlDbType.Bit,form.IsActive);
                if(await category.ExecuteScalarAsync(ct) is null)throw new CatalogueConflictException("Category unavailable.");
            }
            await using var cmd=new SqlCommand(form.Id.HasValue?"""
                UPDATE dbo.Products SET CategoryId=@category,Name=@name,NameAr=@ar,Description=@description,
                    DescriptionAr=@descriptionAr,ProductType=@type,RegularPrice=@price,DiscountPrice=@discount,
                    ProductionMinutes=@minutes,RequireSize=@size,RequireColour=@colour,IsActive=@active
                OUTPUT INSERTED.ProductId WHERE ProductId=@id AND RowVersion=@version AND ProductCode=@code AND ProductType=@type AND @type IN(1,2);
                """:"""
                INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,Description,DescriptionAr,ProductType,RegularPrice,DiscountPrice,
                    ProductionMinutes,RequireSize,RequireColour,IsActive)
                OUTPUT INSERTED.ProductId VALUES(@category,@code,@name,@ar,@description,@descriptionAr,@type,@price,@discount,@minutes,@size,@colour,@active);
                """,conn,tx);
            CatalogueSql.Add(cmd,"@category",SqlDbType.Int,form.CategoryId);
            CatalogueSql.Add(cmd,"@code",SqlDbType.VarChar,form.Code.Trim(),30);
            CatalogueSql.Add(cmd,"@name",SqlDbType.NVarChar,form.Name.Trim(),200);
            CatalogueSql.Add(cmd,"@ar",SqlDbType.NVarChar,form.NameAr.Trim(),200);
            CatalogueSql.Add(cmd,"@description",SqlDbType.NVarChar,form.Description?.Trim(),-1);
            CatalogueSql.Add(cmd,"@descriptionAr",SqlDbType.NVarChar,form.DescriptionAr?.Trim(),-1);
            CatalogueSql.Add(cmd,"@type",SqlDbType.TinyInt,form.Type);
            Money(cmd,"@price",form.Price);Money(cmd,"@discount",form.Discount);
            CatalogueSql.Add(cmd,"@minutes",SqlDbType.Int,form.ProductionMinutes);
            CatalogueSql.Add(cmd,"@size",SqlDbType.Bit,form.RequireSize);
            CatalogueSql.Add(cmd,"@colour",SqlDbType.Bit,form.RequireColour);
            CatalogueSql.Add(cmd,"@active",SqlDbType.Bit,form.IsActive);
            if(form.Id.HasValue)
            {
                CatalogueSql.Add(cmd,"@id",SqlDbType.Int,form.Id);
                CatalogueSql.Add(cmd,"@version",SqlDbType.Binary,form.Version,8);
            }
            if(await cmd.ExecuteScalarAsync(ct) is not int id)
                throw new CatalogueConflictException("Product changed, code changed or product unavailable. Reload.");
            // Keep previously used mapping identities; omitted options become inactive.
            // Charts are mutable catalogue values, not historical order measurements.
            await using(var reset=new SqlCommand("""
                DELETE FROM dbo.SizeChartValues WHERE ProductId=@id;
                UPDATE dbo.ProductSizes SET IsActive=0 WHERE ProductId=@id;
                UPDATE dbo.ProductColours SET IsActive=0 WHERE ProductId=@id;
                UPDATE dbo.ProductMeasurements SET IsActive=0 WHERE ProductId=@id;
                UPDATE dbo.ProductImages SET IsPrimary=0,IsActive=0 WHERE ProductId=@id;
                """,conn,tx))
            {
                CatalogueSql.Add(reset,"@id",SqlDbType.Int,id);
                await reset.ExecuteNonQueryAsync(ct);
            }
            var sizes=await SaveOptionsAsync(conn,tx,id,form.Sizes,false,ct);
            await SaveOptionsAsync(conn,tx,id,form.Colours,true,ct);
            var fields=new List<int>();
            var seen=new HashSet<int>();
            foreach(var f in form.Measurements)
            {
                int mid=await CatalogueSql.ResolveMeasurementAsync(conn,tx,f,ct);
                if(!seen.Add(mid))throw new ArgumentException("Duplicate product measurement.");
                fields.Add(mid);
                await using var field=new SqlCommand("""
                    UPDATE dbo.ProductMeasurements SET Unit=@unit,MethodPolicy=@method,MinValue=@min,MaxValue=@max,
                        IsRequired=@required,ChoicesJson=@choices,DisplayOrder=@order,IsActive=@active
                    WHERE ProductId=@id AND MeasurementId=@measurement AND InputType=@type;
                    IF @@ROWCOUNT=0
                        INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired,ChoicesJson,DisplayOrder,IsActive)
                        VALUES(@id,@measurement,@type,@unit,@method,@min,@max,@required,@choices,@order,@active);
                    """,conn,tx);
                CatalogueSql.Add(field,"@id",SqlDbType.Int,id);
                CatalogueSql.BindMeasurement(field,mid,f);
                await field.ExecuteNonQueryAsync(ct);
            }
            await CatalogueSql.EnsureUniqueActiveMeasurementsAsync(conn,tx,id,true,ct);
            foreach(var cell in form.Chart)
            {
                await using var chart=new SqlCommand("INSERT dbo.SizeChartValues(ProductId,SizeId,MeasurementId,Value) VALUES(@id,@size,@measurement,@value);",conn,tx);
                CatalogueSql.Add(chart,"@id",SqlDbType.Int,id);
                CatalogueSql.Add(chart,"@size",SqlDbType.Int,sizes[cell.SizeIndex]);
                CatalogueSql.Add(chart,"@measurement",SqlDbType.Int,fields[cell.MeasurementIndex]);
                CatalogueSql.Add(chart,"@value",SqlDbType.Decimal,cell.Value);
                await chart.ExecuteNonQueryAsync(ct);
            }
            foreach(var image in form.Images)
            {
                await using var photo=new SqlCommand("""
                    UPDATE dbo.ProductImages SET DisplayOrder=@order,IsPrimary=@primary,IsActive=@active
                    WHERE ProductId=@id AND ImageId=@image;
                    """,conn,tx);
                CatalogueSql.Add(photo,"@id",SqlDbType.Int,id);
                CatalogueSql.Add(photo,"@image",SqlDbType.Int,image.Id);
                CatalogueSql.Add(photo,"@order",SqlDbType.Int,image.DisplayOrder);
                CatalogueSql.Add(photo,"@primary",SqlDbType.Bit,image.IsPrimary&&!newPrimaryPhotoIndex.HasValue);
                CatalogueSql.Add(photo,"@active",SqlDbType.Bit,image.IsActive);
                if(await photo.ExecuteNonQueryAsync(ct)!=1)throw new ArgumentException("Image does not belong to this product.");
            }
            int nextOrder=form.Images.Count==0?0:checked(form.Images.Max(x=>x.DisplayOrder)+1);
            bool primary=form.Images.Any(x=>x.IsPrimary);
            bool anyActive=form.Images.Any(x=>x.IsActive);
            for(int photoIndex=0;photoIndex<storedNewPhotoPaths.Count;photoIndex++)
            {
                var path=storedNewPhotoPaths[photoIndex];
                await using var photo=new SqlCommand("""
                    INSERT dbo.ProductImages(ProductId,ImagePath,DisplayOrder,IsPrimary,IsActive)
                    VALUES(@id,@path,@order,@primary,1);
                    """,conn,tx);
                CatalogueSql.Add(photo,"@id",SqlDbType.Int,id);
                CatalogueSql.Add(photo,"@path",SqlDbType.NVarChar,path,500);
                CatalogueSql.Add(photo,"@order",SqlDbType.Int,nextOrder++);
                CatalogueSql.Add(photo,"@primary",SqlDbType.Bit,newPrimaryPhotoIndex.HasValue?newPrimaryPhotoIndex.Value==photoIndex:!primary&&!anyActive);
                await photo.ExecuteNonQueryAsync(ct);
                primary=primary||!anyActive;
                anyActive=true;
            }
            if(materials is not null)
            {
                // The product update already checked the submitted version; reuse its
                // current version under the same transaction and exclusive row lock.
                await using var versionCmd=new SqlCommand("SELECT RowVersion FROM dbo.Products WHERE ProductId=@id;",conn,tx);
                CatalogueSql.Add(versionCmd,"@id",SqlDbType.Int,id);
                var currentVersion=(byte[])(await versionCmd.ExecuteScalarAsync(ct))!;
                try{await FreshPurchaseService.SaveRequirementsInTransactionAsync(conn,tx,actor,id,currentVersion,materials,ct);}
                catch(FreshPurchaseConflictException){throw new CatalogueConflictException("Product material mapping changed. Reload and review.");}
            }
            await CatalogueSql.AuditAsync(conn,tx,actor,id,form.Id.HasValue?(short)110:(short)112,4,form.Id.HasValue?"Product.Update":"Product.Create",ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627)
        {
            throw new CatalogueConflictException("Duplicate product code, master or configuration.");
        }
    }

    private static async Task<List<int>> SaveOptionsAsync(SqlConnection conn,SqlTransaction tx,int productId,
        IReadOnlyList<CatalogueOption> options,bool colour,CancellationToken ct)
    {
        // Only these fixed internal identifiers may enter SQL text.
        string master=colour?"Colours":"Sizes", key=colour?"ColourId":"SizeId", map=colour?"ProductColours":"ProductSizes";
        var result=new List<int>();
        var seen=new HashSet<int>();
        foreach(var option in options)
        {
            int oid;
            if(option.Id is int existing)
            {
                await using var read=new SqlCommand($"SELECT {key} FROM dbo.{master} WITH(HOLDLOCK) WHERE {key}=@id AND (IsActive=1 OR @active=0);",conn,tx);
                CatalogueSql.Add(read,"@id",SqlDbType.Int,existing);
                CatalogueSql.Add(read,"@active",SqlDbType.Bit,option.IsActive);
                if(await read.ExecuteScalarAsync(ct) is not int found)throw new ArgumentException("Option unavailable.");
                oid=found;
            }
            else
            {
                await using var insert=new SqlCommand(colour?"""
                    INSERT dbo.Colours(Name,NameAr,HexCode) OUTPUT INSERTED.ColourId VALUES(@name,@ar,@hex);
                    """:"""
                    INSERT dbo.Sizes(Name,NameAr) OUTPUT INSERTED.SizeId VALUES(@name,@ar);
                    """,conn,tx);
                CatalogueSql.Add(insert,"@name",SqlDbType.NVarChar,option.Name.Trim(),colour?200:50);
                CatalogueSql.Add(insert,"@ar",SqlDbType.NVarChar,option.NameAr.Trim(),colour?200:50);
                if(colour)CatalogueSql.Add(insert,"@hex",SqlDbType.Char,option.HexCode,7);
                oid=(int)(await insert.ExecuteScalarAsync(ct)??throw new InvalidOperationException("Option insert failed."));
            }
            if(!seen.Add(oid))throw new ArgumentException("Duplicate product option.");
            result.Add(oid);
            await using var mapping=new SqlCommand($"""
                UPDATE dbo.{map} SET DisplayOrder=@order,IsActive=@active WHERE ProductId=@product AND {key}=@id;
                IF @@ROWCOUNT=0 INSERT dbo.{map}(ProductId,{key},DisplayOrder,IsActive) VALUES(@product,@id,@order,@active);
                """,conn,tx);
            CatalogueSql.Add(mapping,"@product",SqlDbType.Int,productId);
            CatalogueSql.Add(mapping,"@id",SqlDbType.Int,oid);
            CatalogueSql.Add(mapping,"@order",SqlDbType.Int,option.DisplayOrder);
            CatalogueSql.Add(mapping,"@active",SqlDbType.Bit,option.IsActive);
            await mapping.ExecuteNonQueryAsync(ct);
        }
        return result;
    }

    private static void Money(SqlCommand cmd,string name,decimal? amount)
    {
        var p=cmd.Parameters.Add(name,SqlDbType.Decimal);p.Precision=18;p.Scale=3;p.Value=(object?)amount??DBNull.Value;
    }

    private static bool ValidMoney(decimal value)=>value>0&&value<=999999999999999.999m&&decimal.Round(value,3)==value;

    private static void Validate(CatalogueProductForm f,IReadOnlyList<string> newPhotos)
    {
        // Keep server-side rules authoritative; name the failing field instead of returning one generic error.
        string T(string en,string ar)=>System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
        if(string.IsNullOrWhiteSpace(f.Code)||f.Code.Trim().Length>30||
            f.Code.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'&&c!='_'))
            throw new ArgumentException(T("Product code: use up to 30 letters, digits, hyphens or underscores.","رمز المنتج: استخدم حتى ٣٠ حرفاً لاتينياً أو رقماً أو شرطة أو شرطة سفلية."));
        if(string.IsNullOrWhiteSpace(f.Name)||f.Name.Trim().Length>200)
            throw new ArgumentException(T("English name: enter a name of up to 200 characters.","الاسم الإنجليزي: أدخل اسماً لا يتجاوز ٢٠٠ حرف."));
        if(string.IsNullOrWhiteSpace(f.NameAr)||f.NameAr.Trim().Length>200)
            throw new ArgumentException(T("Arabic name: enter a name of up to 200 characters.","الاسم العربي: أدخل اسماً لا يتجاوز ٢٠٠ حرف."));
        if(f.Id is <=0||(f.Id.HasValue?f.Version?.Length!=8:f.Version is not null))
            throw new ArgumentException(T("Invalid product record. Reopen the product and try again.","سجل المنتج غير صالح. أعد فتح المنتج وحاول مجدداً."));
        if(f.CategoryId<=0)
            throw new ArgumentException(T("Category: select a category.","الفئة: اختر فئة."));
        if(f.Type is <1 or >2)
            throw new ArgumentException(T("Product type: select a supported product type.","نوع المنتج: اختر نوعاً مدعوماً."));
        if(!ValidMoney(f.Price))
            throw new ArgumentException(T("Price: enter a positive KWD amount with up to three decimal places within the supported range.","السعر: أدخل مبلغاً موجباً بالدينار الكويتي ضمن النطاق المسموح وبحد أقصى ثلاث منازل عشرية."));
        if(f.Discount is decimal discount&&(!ValidMoney(discount)||discount>=f.Price))
            throw new ArgumentException(T("Discount price: enter a positive amount lower than the regular price, with up to three decimal places.","سعر الخصم: أدخل مبلغاً موجباً أقل من السعر العادي وبحد أقصى ثلاث منازل عشرية."));
        if(f.Description?.Length>20000||f.DescriptionAr?.Length>20000)
            throw new ArgumentException(T("Description: each description must not exceed 20,000 characters.","الوصف: يجب ألا يتجاوز كل وصف ٢٠٠٠٠ حرف."));
        if(f.Type==1?f.ProductionMinutes.HasValue:(f.ProductionMinutes is <=0||(f.IsActive&&!f.ProductionMinutes.HasValue)))
            throw new ArgumentException(T("Production minutes: enter a positive duration for active tailoring products; leave it empty for ready-made products.","مدة الإنتاج: أدخل مدة موجبة لمنتجات التفصيل النشطة واتركها فارغة للمنتجات الجاهزة."));
        if(f.Sizes is null||f.Colours is null||f.Measurements is null||f.Chart is null||f.Images is null||newPhotos is null||
            f.Sizes.Count>200||f.Colours.Count>200||f.Measurements.Count>200||f.Chart.Count>40000||f.Images.Count+newPhotos.Count>100)
            throw new ArgumentException(T("Product configuration: missing or too many sizes, colours, measurements, chart cells or photos.","إعداد المنتج: المقاسات أو الألوان أو القياسات أو خلايا الجدول أو الصور مفقودة أو تتجاوز الحد المسموح."));
        if(f.Type==1&&(f.Measurements.Any(x=>x.IsActive)||f.Chart.Count!=0))
            throw new ArgumentException(T("Ready-made products do not require tailoring measurements or a production size chart.","المنتجات الجاهزة لا تتطلب قياسات التفصيل أو جدول مقاسات الإنتاج."));
        if(f.IsActive&&f.RequireSize&&!f.Sizes.Any(x=>x.IsActive))
            throw new ArgumentException(T("Sizes: select at least one active size.","المقاسات: اختر مقاساً نشطاً واحداً على الأقل."));
        if(f.IsActive&&f.RequireColour&&!f.Colours.Any(x=>x.IsActive))
            throw new ArgumentException(T("Colours: select at least one active colour.","الألوان: اختر لوناً نشطاً واحداً على الأقل."));
        foreach(var (items,colour) in new[]{(f.Sizes,false),(f.Colours,true)})
            foreach(var o in items)
            {
                if(o.Id is <=0||o.DisplayOrder<0)throw new ArgumentException("Invalid option.");
                if(!o.Id.HasValue)
                {
                    var name=CatalogueSql.Required(o.Name,colour?200:50);
                    var arabic=CatalogueSql.Required(o.NameAr,colour?200:50);
                    if(colour&&(name.Equals(arabic,StringComparison.OrdinalIgnoreCase)||
                        !name.Any(char.IsAsciiLetter)||!arabic.Any(c=>c is >= '\u0600' and <= '\u06ff' && char.IsLetter(c))))
                        throw new ArgumentException(T("Colours: enter distinct English and Arabic names.",
                            "الألوان: أدخل اسمين مختلفين بالإنجليزية والعربية."));
                }
                if(o.HexCode is string hex&&(!colour||hex.Length!=7||hex[0]!='#'||!hex.Skip(1).All(Uri.IsHexDigit)))
                    throw new ArgumentException("Invalid colour code.");
            }
        foreach(var field in f.Measurements)CatalogueSql.Validate(field);
        var cells=new HashSet<(int,int)>();
        foreach(var c in f.Chart)
        {
            if(c.SizeIndex<0||c.SizeIndex>=f.Sizes.Count||c.MeasurementIndex<0||c.MeasurementIndex>=f.Measurements.Count||
                !cells.Add((c.SizeIndex,c.MeasurementIndex))||!f.Sizes[c.SizeIndex].IsActive)
                throw new ArgumentException("Invalid chart reference.");
            var field=f.Measurements[c.MeasurementIndex];
            if(!field.IsActive||field.InputType!=1||c.Value<0||c.Value>9999999.99m||decimal.Round(c.Value,2)!=c.Value||
                (field.MinValue.HasValue&&c.Value<field.MinValue.Value)||(field.MaxValue.HasValue&&c.Value>field.MaxValue.Value))
                throw new ArgumentException("Invalid chart value.");
        }
        if(f.Images.Any(x=>x.Id<=0||x.DisplayOrder<0||x.DisplayOrder>100000||(!x.IsActive&&x.IsPrimary))||
            f.Images.Select(x=>x.Id).Distinct().Count()!=f.Images.Count||f.Images.Count(x=>x.IsPrimary)>1||
            newPhotos.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>500||Path.IsPathRooted(x)||x.Contains("..")||
                x.Contains(':')||!new[]{".jpg",".jpeg",".png",".webp"}.Contains(Path.GetExtension(x),StringComparer.OrdinalIgnoreCase))||
            newPhotos.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=newPhotos.Count)
            throw new ArgumentException("Invalid product images.");
    }
}
