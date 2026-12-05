using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshActivationReview(int ProductId,string Code,string Name,string NameAr,byte Type,bool Active,
    bool IdentityValid,bool CategoryValid,bool CategoryActive,bool PriceValid,bool DurationValid,
    bool MeasurementPresent,bool MeasurementValid,bool OptionsValid,bool ChartValid,bool GuideValid,
    bool ConfigurationActive,bool ImageRecorded);

public sealed partial class FreshProductService
{
    // Read-only review. No publication token, approval, or activation is issued.
    public async Task<FreshActivationReview?> ActivationReviewAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            WITH selected AS (
                SELECT ProductId,CategoryId,CategoryType,ProductType,ProductCode,Name,NameAr,RegularPrice,DiscountPrice,
                    EstimatedMinutes,SizeGuideId,IsActive FROM dbo.Products WHERE ProductId=@id
            ), ancestry AS (
                SELECT c.CategoryId,c.ParentCategoryId,c.CategoryType,c.IsActive,
                    CAST(1 AS int) AS Depth
                FROM dbo.Categories c JOIN selected p ON p.CategoryId=c.CategoryId
                UNION ALL
                SELECT c.CategoryId,c.ParentCategoryId,c.CategoryType,c.IsActive,a.Depth+1
                FROM dbo.Categories c JOIN ancestry a ON a.ParentCategoryId=c.CategoryId
                WHERE a.Depth<32
            ), fields AS (
                SELECT m.* FROM dbo.MeasurementDefinitions m CROSS JOIN selected p
                WHERE m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId)
            ), options AS (
                SELECT o.* FROM dbo.ProductOptions o WHERE o.ProductId=@id
            )
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,p.IsActive,
                CAST(CASE WHEN LEN(LTRIM(RTRIM(p.Name)))>0 AND LEN(LTRIM(RTRIM(p.NameAr)))>0 AND LEN(LTRIM(RTRIM(p.ProductCode)))>0 THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN ((p.ProductType IN(1,2) AND p.CategoryType=1) OR (p.ProductType=3 AND p.CategoryType=2))
                    AND EXISTS(SELECT 1 FROM ancestry WHERE ParentCategoryId IS NULL)
                    AND NOT EXISTS(SELECT 1 FROM ancestry WHERE CategoryType<>p.CategoryType) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN EXISTS(SELECT 1 FROM ancestry WHERE ParentCategoryId IS NULL)
                    AND NOT EXISTS(SELECT 1 FROM ancestry WHERE IsActive=0) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.RegularPrice>0 AND (p.DiscountPrice IS NULL OR (p.DiscountPrice>0 AND p.DiscountPrice<p.RegularPrice)) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.ProductType=1 OR p.EstimatedMinutes>0 THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.ProductType<>2 OR EXISTS(SELECT 1 FROM fields WHERE InputType=1 AND IsRequired=1) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM fields GROUP BY FieldCode HAVING COUNT(*)>1)
                    AND NOT EXISTS(SELECT 1 FROM fields f WHERE
                        LEN(LTRIM(RTRIM(f.FieldCode)))=0 OR LEN(LTRIM(RTRIM(f.Name)))=0 OR LEN(LTRIM(RTRIM(f.NameAr)))=0
                        OR (f.InputType=1 AND (f.Unit IS NULL OR f.Unit NOT IN('cm','in','mm') OR f.MinValue<0 OR f.MaxValue<0 OR f.MinValue>f.MaxValue OR f.OptionsJson IS NOT NULL))
                        OR (f.InputType IN(2,3) AND (f.Unit IS NOT NULL OR f.MinValue IS NOT NULL OR f.MaxValue IS NOT NULL))
                        OR (f.InputType=2 AND f.OptionsJson IS NOT NULL)
                        OR (f.InputType=3 AND (f.OptionsJson IS NULL OR LEFT(LTRIM(f.OptionsJson),1)<>'['
                            OR (SELECT COUNT(*) FROM OPENJSON(CASE WHEN ISJSON(f.OptionsJson)=1 THEN f.OptionsJson ELSE N'[]' END)) NOT BETWEEN 2 AND 30
                            OR EXISTS(SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(f.OptionsJson)=1 THEN f.OptionsJson ELSE N'[]' END)
                                WHERE [type]<>1 OR LEN(LTRIM(RTRIM([value]))) NOT BETWEEN 1 AND 100)
                            OR EXISTS(SELECT LTRIM(RTRIM([value])) FROM OPENJSON(CASE WHEN ISJSON(f.OptionsJson)=1 THEN f.OptionsJson ELSE N'[]' END)
                                GROUP BY LTRIM(RTRIM([value])) HAVING COUNT(*)>1)))) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM options o WHERE LEN(LTRIM(RTRIM(o.Name)))=0 OR LEN(LTRIM(RTRIM(o.NameAr)))=0
                    OR (o.OptionType=1 AND o.HexCode IS NOT NULL)
                    OR (o.HexCode IS NOT NULL AND (LEFT(o.HexCode,1)<>'#' OR SUBSTRING(o.HexCode,2,6) COLLATE Latin1_General_100_BIN2 LIKE '%[^0-9A-Fa-f]%'))) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.SizeChartValues v
                    LEFT JOIN fields f ON f.MeasurementId=v.MeasurementId
                    LEFT JOIN options o ON o.OptionId=v.SizeOptionId AND o.OptionType=1
                    WHERE v.ProductId=@id AND (f.MeasurementId IS NULL OR f.InputType<>1 OR o.OptionId IS NULL OR v.Value<=0 OR v.Value<f.MinValue OR v.Value>f.MaxValue))
                    THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.SizeGuideId IS NULL OR EXISTS(SELECT 1 FROM dbo.SizeGuides g WHERE g.SizeGuideId=p.SizeGuideId AND g.IsActive=1 AND ISJSON(g.GuideJson)=1) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM fields WHERE IsActive=0)
                    AND NOT EXISTS(SELECT 1 FROM options WHERE IsActive=0) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.ProductImages i WHERE i.ProductId=@id AND i.IsActive=1 AND i.IsPrimary=1 AND LEN(LTRIM(RTRIM(i.ImagePath)))>0) THEN 1 ELSE 0 END AS bit)
            FROM selected p OPTION(MAXRECURSION 32);
            """,conn,tx);
        Id(cmd,"@id",id);
        FreshActivationReview? result=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            if(await rd.ReadAsync(ct))
                result=new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),rd.GetBoolean(5),
                    rd.GetBoolean(6),rd.GetBoolean(7),rd.GetBoolean(8),rd.GetBoolean(9),rd.GetBoolean(10),
                    rd.GetBoolean(11),rd.GetBoolean(12),rd.GetBoolean(13),rd.GetBoolean(14),rd.GetBoolean(15),rd.GetBoolean(16),rd.GetBoolean(17));
        await tx.CommitAsync(ct);
        return result;
    }
}
