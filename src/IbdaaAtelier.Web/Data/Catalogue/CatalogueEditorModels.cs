namespace IbdaaAtelier.Web.Data.Catalogue;

public sealed record CatalogueCategoryChoice(int Id,string Name,string NameAr,bool IsActive);
public sealed record CatalogueReferences(IReadOnlyList<CatalogueCategoryChoice> Categories,
    IReadOnlyList<CatalogueOption> Sizes,IReadOnlyList<CatalogueOption> Colours,
    IReadOnlyList<CatalogueMeasurement> Measurements,
    IReadOnlyDictionary<int,List<CatalogueMeasurement>> CategoryDefaults);
public sealed record CatalogueCategoryEditor(CatalogueCategoryForm Form,CatalogueReferences References);
public sealed record CatalogueProductEditor(CatalogueProductForm Form,CatalogueReferences References);
