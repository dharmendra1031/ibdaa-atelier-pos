using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

// Client's 6 December 2026 proposal, not an approved selling-price list.
public sealed record FreshAlterationProposal(string Code,string Name,string NameAr,decimal Price,bool From);
public sealed record FreshAlterationReview(int? CategoryId,IReadOnlyList<FreshAlterationProposal> Proposals,IReadOnlyList<FreshProductRow> Existing);
public sealed partial class FreshProductService
{
    public const string AlterationCategoryName="Alteration & Repair Services";
    public const string AlterationCategoryNameAr="خدمات التعديل والإصلاح";
    public static IReadOnlyList<FreshAlterationProposal> AlterationProposals {get;}=Array.AsReadOnly(new FreshAlterationProposal[]{
        new("IBD-ALT-01","Dishdasha Length Shortening","تقصير طول الدشداشة",2.000m,false),
        new("IBD-ALT-02","Dishdasha Sleeve Shortening","تقصير الأكمام للدشداشة",2.000m,false),
        new("IBD-ALT-03","Dishdasha Side Slimming","تضييق جوانب الدشداشة",3.000m,false),
        new("IBD-ALT-04","Chest Adjustment","تعديل عرض الصدر",3.000m,false),
        new("IBD-ALT-05","Trouser Length Shortening","تقصير طول البنطلون",2.000m,false),
        new("IBD-ALT-06","Waist Adjustment (Tightening / Loosening)","تضييق أو توسيع الخصر",2.500m,false),
        new("IBD-ALT-07","Trouser Leg Slimming","تضييق أرجل البنطلون",2.500m,false),
        new("IBD-ALT-08","Shirt Sleeve Shortening","تقصير أكمام القميص",2.000m,false),
        new("IBD-ALT-09","Shirt Length Shortening","تقصير طول القميص",2.500m,false),
        new("IBD-ALT-10","Moroccan Garment Size Adjustment","تعديل مقاس الملابس المغربية",3.000m,true),
        new("IBD-ALT-11","Moroccan Garment Sleeve Adjustment","تعديل أكمام الملابس المغربية",2.500m,false),
        new("IBD-ALT-12","Zipper Repair or Replacement","إصلاح أو تبديل السحاب",2.000m,true),
        new("IBD-ALT-13","Seam Repair","إصلاح الخياطة",1.500m,true),
        new("IBD-ALT-14","Tear Repair","إصلاح التمزق",1.500m,true)
    });
    public async Task<FreshAlterationReview> AlterationReviewAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        int? category=null;
        await using(var cmd=new SqlCommand("SELECT CategoryId FROM dbo.Categories WHERE CategoryType=2 AND ParentCategoryId IS NULL AND Name=@name",conn,tx))
        {
            cmd.Parameters.Add("@name",SqlDbType.NVarChar,100).Value=AlterationCategoryName;
            var found=await cmd.ExecuteScalarAsync(ct);if(found is int id)category=id;
        }
        var rows=new List<FreshProductRow>();
        await using(var cmd=new SqlCommand("""
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,c.Name,p.ProductType,p.RegularPrice,p.DiscountPrice,p.IsActive
            FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType
            WHERE p.ProductCode LIKE 'IBD-ALT-%' ORDER BY p.ProductCode;
            """,conn,tx))
        {
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))rows.Add(Row(rd));
        }
        await tx.CommitAsync(ct);
        return new(category,AlterationProposals,rows);
    }
}
