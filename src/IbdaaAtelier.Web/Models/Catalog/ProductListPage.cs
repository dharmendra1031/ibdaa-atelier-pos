namespace IbdaaAtelier.Web.Models.Catalog;

public sealed record ProductListRow(
    int ProductId,
    string ProductCode,
    string Name,
    string? NameAr,
    int CategoryId,
    string CategoryName,
    string? CategoryNameAr,
    decimal RegularPrice,
    decimal? DiscountPrice,
    bool IsActive,
    string? ImagePath);

public sealed class ProductListPage
{
    public List<ProductListRow> Products { get; init; } = [];
    public int Page { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public string Search { get; init; } = "";
    public int? CategoryId { get; init; }
    public string Status { get; init; } = "";
    public List<ProductCategory> Categories { get; init; } = [];
}
