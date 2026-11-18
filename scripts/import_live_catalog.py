"""One-time, repeat-safe IBDAA_TEST import of the public IBDAA catalogue."""
import concurrent.futures
import json
import re
import subprocess
import tempfile
import urllib.request
from datetime import datetime, timezone
from decimal import Decimal
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[1]
WEB = ROOT / "src/IbdaaAtelier.Web/wwwroot"
SITE = "https://ibdaaatelier.com"
API = "https://api.ibdaaatelier.com"
DB = "IBDAA_TEST"


def get(url, headers=None):
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers or {}), timeout=45) as response:
        return response.read(), response.headers.get_content_type()


def literal(value):
    if value is None:
        return "NULL"
    return "N'" + str(value).replace("'", "''") + "'"


def fetch_image(task):
    product, index, url = task
    parsed = urlparse(url)
    if parsed.hostname != "api.ibdaaatelier.com" or not parsed.path.startswith("/storage/v1/object/public/product-images/"):
        raise ValueError(f"Unexpected image URL: {url}")
    extension = Path(parsed.path).suffix.lower()
    if extension not in {".jpg", ".jpeg", ".png", ".webp"}:
        raise ValueError(f"Unsupported image type: {url}")
    relative = f"/uploads/products/site-{product['id']}/{index:02d}{extension}"
    target = WEB / relative.lstrip("/")
    if not target.exists() or target.stat().st_size == 0:
        try:
            data, mime = get(url)
        except Exception as error:
            raise RuntimeError(f"Image download failed: {url}") from error
        if not mime.startswith("image/") or not data:
            raise ValueError(f"Invalid image response: {url}")
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
    return product["id"], index, relative


def main():
    html, _ = get(SITE)
    bundle_path = re.search(rb'src="(/assets/index-[^\"]+\.js)"', html).group(1).decode()
    bundle, _ = get(SITE + bundle_path)
    # The site's public client key is used only in memory, never written to disk.
    key = re.search(rb'eyJhbGciOiJIUzI1Ni[^"\']+', bundle).group().decode()
    headers = {"apikey": key, "Authorization": "Bearer " + key}
    products = json.loads(get(API + "/rest/v1/products?select=id,name_en,name_ar,description_en,description_ar,price,compare_at_price,images,category_id,sort_order,is_active,sizes,colors,custom_fields&is_active=eq.true&order=sort_order.asc", headers)[0])
    categories = json.loads(get(API + "/rest/v1/categories?select=id,name_ar,slug,is_active", headers)[0])
    guides = json.loads(get(API + "/rest/v1/size_charts?select=slug,columns,rows,is_default", headers)[0])
    if len(products) < 30 or any(not p.get("images") or not p.get("sizes") or p.get("price") is None for p in products):
        raise ValueError("Catalogue is unexpectedly incomplete; database was not changed")
    category_by_id = {c["id"]: c for c in categories}
    if any(p["category_id"] not in category_by_id for p in products):
        raise ValueError("Missing category metadata")
    if sum(bool(guide.get("is_default")) for guide in guides) != 1:
        raise ValueError("Expected one public default size guide")
    tasks = [(p, i, url) for p in products for i, url in enumerate(p["images"])]
    images = []
    failed = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
        futures = {pool.submit(fetch_image, task): task for task in tasks}
        for future in concurrent.futures.as_completed(futures):
            try:
                images.append(future.result())
            except Exception as error:
                failed.append(str(error))
    if failed:
        print(f"Unavailable source images ({len(failed)}):")
        for error in failed:
            print(error)
    if any(not any(image[0] == p["id"] for image in images) for p in products):
        raise ValueError("A product has no downloadable image; database was not changed")
    paths = {(pid, index): path for pid, index, path in images}

    lines = [
        "SET XACT_ABORT ON; SET QUOTED_IDENTIFIER ON; SET ANSI_NULLS ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET NUMERIC_ROUNDABORT OFF;",
        "IF DB_NAME() <> N'IBDAA_TEST' THROW 51360, 'TEST database only.', 1;",
        "IF OBJECT_ID(N'dbo.ProductColors',N'U') IS NULL THROW 51361, 'Apply 043_product_options.sql first.', 1;",
        "IF OBJECT_ID(N'dbo.SizeGuides',N'U') IS NULL THROW 51362, 'Apply 045_size_guide_and_category_identity.sql first.', 1;",
        "BEGIN TRANSACTION;",
        "IF OBJECT_ID(N'dbo.WebsiteProductImportMap', N'U') IS NULL CREATE TABLE dbo.WebsiteProductImportMap (SourceProductId uniqueidentifier NOT NULL PRIMARY KEY, ProductId int NOT NULL UNIQUE REFERENCES dbo.Products(ProductId), ImportedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());",
    ]
    lines.append("UPDATE dbo.SizeGuides SET IsDefault=0 WHERE IsDefault=1;")
    for guide in guides:
        slug = guide["slug"]
        columns = json.dumps(guide["columns"], ensure_ascii=False)
        guide_rows = json.dumps(guide["rows"], ensure_ascii=False)
        default = 1 if guide.get("is_default") else 0
        lines.append(f"IF EXISTS(SELECT 1 FROM dbo.SizeGuides WHERE SourceSlug={literal(slug)}) UPDATE dbo.SizeGuides SET ColumnsJson={literal(columns)},RowsJson={literal(guide_rows)},IsDefault={default},UpdatedAtUtc=SYSUTCDATETIME() WHERE SourceSlug={literal(slug)} ELSE INSERT dbo.SizeGuides(SourceSlug,ColumnsJson,RowsJson,IsDefault) VALUES({literal(slug)},{literal(columns)},{literal(guide_rows)},{default});")
    category_names = {
        "المغربي التقليدي": "Traditional Moroccan",
        "المغربي الكاجوال": "Casual Moroccan",
        "كاجوال ترند": "Casual Trend",
        "خدمة تفصيل الدشداشة": "Dishdasha Tailoring",
    }
    for cat in categories:
        arabic = cat["name_ar"].strip()
        english = category_names.get(arabic, arabic)
        lines.append(f"IF NOT EXISTS (SELECT 1 FROM dbo.ProductCategories WHERE NameAr={literal(arabic)}) INSERT dbo.ProductCategories(Name,NameAr,DisplayOrder) VALUES ({literal(english)},{literal(arabic)},0);")
    lines.append("DECLARE @ProductId int;")
    for order, p in enumerate(products):
        source_id = p["id"]
        cat = category_by_id[p["category_id"]]["name_ar"].strip()
        price = Decimal(str(p["price"]))
        compare = Decimal(str(p["compare_at_price"])) if p.get("compare_at_price") is not None else Decimal(0)
        regular = max(price, compare)
        discount = price if compare > price else None
        name = (p.get("name_en") or p["name_ar"]).strip()
        if name == "Épure Jabador":
            lookup_name = "Epure Jabador"
        else:
            lookup_name = name
        name_ar = p["name_ar"].strip()
        desc = (p.get("description_en") or "")[:2000]
        desc_ar = (p.get("description_ar") or "")[:2000]
        lines += [
            f"SET @ProductId=(SELECT ProductId FROM dbo.WebsiteProductImportMap WHERE SourceProductId='{source_id}');",
            f"IF @ProductId IS NULL SET @ProductId=(SELECT ProductId FROM dbo.Products WHERE Name={literal(lookup_name)} OR LTRIM(RTRIM(NameAr))={literal(name_ar)});",
            "IF @ProductId IS NULL BEGIN",
            f"INSERT dbo.Products(CategoryId,Name,NameAr,Description,DescriptionAr,ProductType,RegularPrice,DiscountPrice,DisplayOrder,IsActive) VALUES ((SELECT TOP 1 CategoryId FROM dbo.ProductCategories WHERE NameAr={literal(cat)}),{literal(name)},{literal(name_ar)},{literal(desc)},{literal(desc_ar)},N'Ready-made',{regular:.3f},{'NULL' if discount is None else f'{discount:.3f}'},{order + 1},1);",
            "SET @ProductId=CONVERT(int,SCOPE_IDENTITY()); END;",
            f"IF NOT EXISTS (SELECT 1 FROM dbo.WebsiteProductImportMap WHERE SourceProductId='{source_id}') INSERT dbo.WebsiteProductImportMap(SourceProductId,ProductId) VALUES ('{source_id}',@ProductId);",
            "BEGIN",
            f"UPDATE dbo.Products SET CategoryId=(SELECT TOP 1 CategoryId FROM dbo.ProductCategories WHERE NameAr={literal(cat)}),Name={literal(name)},NameAr={literal(name_ar)},Description={literal(desc)},DescriptionAr={literal(desc_ar)},RegularPrice={regular:.3f},DiscountPrice={'NULL' if discount is None else f'{discount:.3f}'},DisplayOrder={order + 1},IsActive=1 WHERE ProductId=@ProductId;",
            "DELETE dbo.ProductImages WHERE ProductId=@ProductId AND ImagePath LIKE N'/uploads/products/site-%'; END;",
        ]
        available = sorted(index for pid, index, _ in images if pid == source_id)
        for display_order, index in enumerate(available):
            lines.append(f"IF NOT EXISTS (SELECT 1 FROM dbo.ProductImages WHERE ProductId=@ProductId AND ImagePath={literal(paths[source_id,index])}) INSERT dbo.ProductImages(ProductId,ImagePath,IsPrimary,DisplayOrder) VALUES (@ProductId,{literal(paths[source_id,index])},CASE WHEN {display_order}=0 AND NOT EXISTS(SELECT 1 FROM dbo.ProductImages WHERE ProductId=@ProductId AND IsPrimary=1) THEN 1 ELSE 0 END,{display_order});")
        size_names = []
        for display_order, size in enumerate(p["sizes"]):
            size = str(size).strip()
            if not size or size in size_names or len(size) > 30:
                raise ValueError("Invalid or duplicate public size")
            size_names.append(size)
            lines.append(f"IF EXISTS (SELECT 1 FROM dbo.ProductSizes WHERE ProductId=@ProductId AND Name={literal(size)}) UPDATE dbo.ProductSizes SET IsActive=1,DisplayOrder={display_order} WHERE ProductId=@ProductId AND Name={literal(size)} ELSE INSERT dbo.ProductSizes(ProductId,Name,DisplayOrder) VALUES(@ProductId,{literal(size)},{display_order});")
        lines.append("UPDATE dbo.ProductSizes SET IsActive=0 WHERE ProductId=@ProductId AND Name NOT IN (" + ",".join(map(literal, size_names)) + ");")
        color_names = []
        for display_order, color in enumerate(p.get("colors") or []):
            color_name = color["name"].strip()
            color_name_en = (color.get("name_en") or "").strip() or None
            if not color_name or color_name in color_names or len(color_name) > 100:
                raise ValueError("Invalid or duplicate public color")
            if color_name_en and len(color_name_en) > 100:
                raise ValueError("Invalid English public color name")
            color_names.append(color_name)
            hex_code = color.get("hex")
            if hex_code and not re.fullmatch(r"#[0-9A-Fa-f]{6}", hex_code):
                hex_code = None
            lines.append(f"IF EXISTS (SELECT 1 FROM dbo.ProductColors WHERE ProductId=@ProductId AND Name={literal(color_name)}) UPDATE dbo.ProductColors SET IsActive=1,NameEn=COALESCE({literal(color_name_en)},NameEn),HexCode={literal(hex_code)},DisplayOrder={display_order} WHERE ProductId=@ProductId AND Name={literal(color_name)} ELSE INSERT dbo.ProductColors(ProductId,Name,NameEn,HexCode,DisplayOrder) VALUES(@ProductId,{literal(color_name)},{literal(color_name_en)},{literal(hex_code)},{display_order});")
        lines.append("UPDATE dbo.ProductColors SET IsActive=0 WHERE ProductId=@ProductId" + (" AND Name NOT IN (" + ",".join(map(literal, color_names)) + ")" if color_names else "") + ";")
        field_names = []
        for display_order, field in enumerate(p.get("custom_fields") or []):
            field_name = (field.get("label_en") or field.get("label_ar") or "Additional detail " + field["key"]).strip()
            if field_name == "الطول":
                field_name = "Garment length"
            if not field_name or len(field_name) > 100 or field_name in field_names or field.get("type") not in ("number", "text"):
                raise ValueError("Invalid or duplicate public measurement field")
            field_names.append(field_name)
            kind = field["type"]
            unit = (field.get("unit") or "cm").lower() if kind == "number" else "-"
            if unit not in ("cm", "in", "-"):
                unit = "cm"
            required = 1 if field.get("required") else 0
            field_name_ar = field.get('label_ar') or field_name
            values = f"Name={literal(field_name)},NameAr={literal(field_name_ar)},Unit={literal(unit)},InputType='{kind}',IsRequired={required},IsActive=1,DisplayOrder={display_order}"
            lines.append(f"IF EXISTS (SELECT 1 FROM dbo.MeasurementDefinitions WHERE ProductId=@ProductId AND (Name={literal(field_name)} OR NameAr={literal(field_name_ar)})) UPDATE dbo.MeasurementDefinitions SET {values} WHERE ProductId=@ProductId AND (Name={literal(field_name)} OR NameAr={literal(field_name_ar)}) ELSE INSERT dbo.MeasurementDefinitions(ProductId,Name,NameAr,Unit,InputType,IsRequired,DisplayOrder) VALUES(@ProductId,{literal(field_name)},{literal(field_name_ar)},{literal(unit)},'{kind}',{required},{display_order});")
        lines.append("UPDATE dbo.MeasurementDefinitions SET IsActive=0 WHERE ProductId=@ProductId" + (" AND Name NOT IN (" + ",".join(map(literal, field_names)) + ")" if field_names else "") + ";")
    # Only the known 2026-11-12 catalogue is retired. Historical rows stay intact.
    old_names = ["Casa Breeze Jalabiya", "Presence Jalabiya", "Sultan Gandoura", "Aseel Gandoura", "Dusk Weave Gandoura", "Summer Prestige Gandoura", "Al Hiba Gandoura", "Emerald Kaftan", "Horizon Breeze Kaftan", "Prince of Elegance Jabador", "Blue Kashkha Jabador", "Ibdaa Moroccan Jabador", "Blue Horizon Jabador", "Summer Offer (2 Gandouras + Kaftan)", "Father and Son Moroccan Set", "Summer Breeze"]
    lines.append("UPDATE dbo.Products SET IsActive=0 WHERE Name IN (" + ",".join(map(literal, old_names)) + ") AND ProductId NOT IN (SELECT ProductId FROM dbo.WebsiteProductImportMap);")
    current_ids = ",".join("'" + p["id"] + "'" for p in products)
    lines.append("UPDATE dbo.Products SET IsActive=0 WHERE ProductId IN (SELECT ProductId FROM dbo.WebsiteProductImportMap WHERE SourceProductId NOT IN (" + current_ids + "));")
    lines.append("UPDATE dbo.Products SET IsActive=0 WHERE Name=N'Atlas Jellaba' AND ProductId NOT IN (SELECT ProductId FROM dbo.WebsiteProductImportMap);")
    lines.append("UPDATE dbo.MeasurementDefinitions SET IsActive=0 WHERE CategoryId IS NOT NULL AND Name IN (N'S',N'M',N'L',N'XL',N'XXL',N'XXXL',N'3XL') AND Unit=N'cm';")
    lines += ["COMMIT TRANSACTION;", "SELECT COUNT(*) AS ActiveProducts FROM dbo.Products WHERE IsActive=1;", "SELECT COUNT(*) AS ActiveProductImages FROM dbo.ProductImages i JOIN dbo.Products p ON p.ProductId=i.ProductId WHERE p.IsActive=1;"]
    with tempfile.NamedTemporaryFile("w", encoding="utf-8-sig", suffix=".sql", delete=False) as temp:
        temp.write("\n".join(lines))
        sql_file = Path(temp.name)
    try:
        subprocess.run(["sqlcmd", "-S", "(localdb)\\MSSQLLocalDB", "-d", DB, "-E", "-b", "-I", "-f", "i:65001", "-i", str(sql_file)], check=True)
    finally:
        sql_file.unlink(missing_ok=True)
    print(f"Imported {len(products)} products and {len(images)} images from {SITE}; captured {datetime.now(timezone.utc).isoformat()}")


if __name__ == "__main__":
    main()
