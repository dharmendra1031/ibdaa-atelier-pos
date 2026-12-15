"""Stage the complete verified V41 package in an isolated development test."""
import argparse
import json
import shutil
from pathlib import Path
from verify_originals import manifest, decode, MANIFEST_HASH, PHOTO_COUNT

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--destination", type=Path, required=True)
    parser.add_argument("--sql", type=Path, required=True)
    parser.add_argument("--v2", action="store_true", help="Stage active image mappings on disposable V2 gallery fixture products")
    args = parser.parse_args()
    expected = manifest()
    report = json.loads((args.package/"report.json").read_text())
    assert report["manifest_sha256"] == MANIFEST_HASH and report["expected"] == len(expected) and report["verified"] == len(expected) and report["failed"] == 0
    rows = {r["filename"]: r for r in report["records"]}
    assert len(report["records"]) == len(rows) == len(expected)
    files = args.package/"originals"
    assert {p.name for p in files.iterdir()} == set(rows)
    values = []
    for item in expected:
        row = rows[item["filename"]]
        assert row["status"] == "verified_decode" and all(row.get(k) == v for k,v in item.items())
        file = files/item["filename"]
        assert file.is_file() and not file.is_symlink()
        data = file.read_bytes()
        assert all(row[k] == v for k,v in decode(data,item["format"]).items())
        if item["product_code"]:
            values.append((item["product_code"],"uploads/ibdaa-seed/"+item["filename"],item["display_order"],int(item["primary_candidate"])))
    assert len(values)==PHOTO_COUNT
    args.destination.mkdir(parents=True,exist_ok=False)
    for item in expected:
        shutil.copyfile(files/item["filename"],args.destination/item["filename"])
    if args.v2:
        # These are test-only products with original source codes, not the client's approved catalogue.
        sql = """SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaCatalogueV2_CI' THROW 52400,'Disposable V2 database only',1;
BEGIN TRAN;
DECLARE @images TABLE(ProductCode varchar(30),ImagePath nvarchar(260) PRIMARY KEY,DisplayOrder int,IsPrimary bit);
INSERT @images VALUES
"""
        sql += ",\n".join(f"('{code}',N'{path}',{order},{primary})" for code,path,order,primary in values)
        sql += f""";
IF EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode IN(SELECT ProductCode FROM @images))
    THROW 52401,'Gallery fixture already exists',1;
INSERT dbo.Categories(Name,NameAr,IsActive) VALUES(N'Original gallery CI fixture',N'فئة صور الاختبار',1);
DECLARE @category int=CONVERT(int,SCOPE_IDENTITY());
INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,IsActive)
SELECT DISTINCT @category,ProductCode,N'Gallery fixture '+ProductCode,N'اختبار الصور '+ProductCode,2,1.000,60,1 FROM @images;
INSERT dbo.ProductImages(ProductId,ImagePath,DisplayOrder,IsPrimary,IsActive)
SELECT p.ProductId,i.ImagePath,i.DisplayOrder,i.IsPrimary,1 FROM @images i JOIN dbo.Products p ON p.ProductCode=i.ProductCode;
IF (SELECT COUNT(*) FROM dbo.Products WHERE CategoryId=@category)<>45 OR
   (SELECT COUNT(*) FROM dbo.ProductImages i JOIN dbo.Products p ON p.ProductId=i.ProductId WHERE p.CategoryId=@category)<>{PHOTO_COUNT} OR
   (SELECT COUNT(*) FROM dbo.ProductImages i JOIN dbo.Products p ON p.ProductId=i.ProductId WHERE p.CategoryId=@category AND i.IsPrimary=1)<>45
    THROW 52403,'V2 gallery fixture count mismatch',1;
COMMIT;
PRINT 'PASS: V2 test-only 45 source codes, {PHOTO_COUNT} original image mappings, 45 primary images';
"""
        args.sql.write_text(sql,encoding="utf-8")
        print(f"PASS: staged {len(expected)} original files after independent byte-hash and decode verification")
        return
    sql = """SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52400,'Development database only',1;
BEGIN TRAN;
DECLARE @images TABLE(ProductCode varchar(20),ImagePath nvarchar(260) PRIMARY KEY,DisplayOrder smallint,IsPrimary bit);
INSERT @images VALUES
"""
    sql += ",\n".join(f"('{code}',N'{path}',{order},{primary})" for code,path,order,primary in values)
    sql += f""";
IF (SELECT COUNT(DISTINCT i.ProductCode) FROM @images i JOIN dbo.Products p WITH(UPDLOCK,HOLDLOCK) ON p.ProductCode=i.ProductCode WHERE p.IsActive=0)<>45
    THROW 52401,'Missing or active catalogue product',1;
IF EXISTS(SELECT 1 FROM dbo.ProductImages x WHERE x.ImagePath LIKE N'uploads/ibdaa-seed/%' AND NOT EXISTS(
    SELECT 1 FROM @images i JOIN dbo.Products p ON p.ProductCode=i.ProductCode WHERE x.ProductId=p.ProductId AND x.ImagePath=i.ImagePath
    AND x.DisplayOrder=i.DisplayOrder AND x.IsPrimary=i.IsPrimary AND x.IsActive=0))
    THROW 52402,'Existing image mapping conflict',1;
INSERT dbo.ProductImages(ProductId,ImagePath,DisplayOrder,IsPrimary,IsActive)
SELECT p.ProductId,i.ImagePath,i.DisplayOrder,i.IsPrimary,0 FROM @images i JOIN dbo.Products p ON p.ProductCode=i.ProductCode
WHERE NOT EXISTS(SELECT 1 FROM dbo.ProductImages x WITH(UPDLOCK,HOLDLOCK) WHERE x.ImagePath=i.ImagePath);
IF (SELECT COUNT(*) FROM dbo.ProductImages WHERE ImagePath LIKE N'uploads/ibdaa-seed/%')<>{PHOTO_COUNT}
    THROW 52403,'Original image count mismatch',1;
COMMIT;
PRINT 'PASS: {PHOTO_COUNT} original image paths, inactive, mapped to 45 products';
"""
    args.sql.write_text(sql,encoding="utf-8")
    print(f"PASS: staged {len(expected)} original files after independent byte-hash and decode verification; prepared {PHOTO_COUNT} inactive image rows")
if __name__=="__main__":
    main()
