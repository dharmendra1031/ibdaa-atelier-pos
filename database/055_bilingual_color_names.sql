/* Add English display names while retaining the original Arabic catalogue names and order snapshots. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51594, 'Set the exact approved TEST database name.', 1;
IF OBJECT_ID(N'dbo.ProductColors', N'U') IS NULL OR COL_LENGTH(N'dbo.ProductColors', N'NameEn') IS NOT NULL
    THROW 51595, 'Bilingual color names already installed or color table missing.', 1;

SET XACT_ABORT ON;
BEGIN TRANSACTION;
ALTER TABLE dbo.ProductColors ADD NameEn NVARCHAR(100) NULL;
GO

/* Translations of the 30 public catalogue color descriptions imported into TEST. */
UPDATE c SET NameEn = v.NameEn
FROM dbo.ProductColors AS c
JOIN (VALUES
 (N'اللون الأسود الملكي والتحديد باللون البيج الدافئ', N'Royal black with warm beige trim'),
 (N'اللون السكري/الأوف وايت الناعم مع تقليمات طولية خفيفة ناعمة من نفس اللون', N'Soft off-white with subtle tonal vertical stripes'),
 (N'اللون الأبيض الناصع', N'Bright white'),
 (N'اللون الأبيض/السكري الناصع والتطريز الفاخر باللون الرمادي الداكن', N'Bright off-white with dark grey embroidery'),
 (N'اللون السكري (الأوف وايت) والتطريز الذهبي الفاخر', N'Off-white with gold embroidery'),
 (N'(مقلم) باللونين الأوف وايت (السكري) والرمادي مع تحديد باللون الأسود الفخر', N'Off-white and grey stripes with black trim'),
 (N'أسود فاخر مع لمسات ذهبية زاهية.', N'Black with bright gold accents'),
 (N'اللون الرمادي الغامق (الفحمي) والتحديد باللون الفضي/الرمادي الفاتح', N'Charcoal grey with silver trim'),
 (N'السلهام باللون الأسود  الفاخر، مع جلابة داخلية باللون الرمادي الداكن', N'Black selham with dark grey inner jellaba'),
 (N'اللون الأسود الفاخر المحدد بـ "سفيفة" باللون البني/الجملي', N'Black with camel-brown sfifa trim'),
 (N'اللون الأصفر الهادئ (الليموني)', N'Soft lemon yellow'),
 (N'اللون البني الدافئ والتحديد بالأسود الفاخر', N'Warm brown with black trim'),
 (N'الأخضر الزيتي الداكن', N'Dark olive green'),
 (N'طقم شتوي مكون من سلهام باللون الأسود الفاخر (بمحيط ذهبي) وجلابة داخلية باللون البني الزيتي.', N'Black selham with gold edging and olive-brown inner jellaba'),
 (N'اللون الخردلي/البني الذهبي الدافئ،', N'Warm mustard and golden brown'),
 (N'أزرق ملكي زاهي بتطريز عاجي.', N'Bright royal blue with ivory embroidery'),
 (N'أبيض عاجي / أوف وايت (Warm Ivory)، مع خطوط وتفاصيل أزرق فخم (Royal Blue).', N'Warm ivory with royal blue detailing'),
 (N'للون الأزرق السماوي', N'Sky blue'),
 (N'اللون الأسود الفاخر والتطريز الذهبي مع بطانة دافئة باللون الجملي/البيج', N'Black with gold embroidery and camel-beige lining'),
 (N'أسود فاخر بتطريز أسود مدمج.', N'Black with tonal black embroidery'),
 (N'مخطط مقلم بلونين (الأوف وايت والأزرق السماوي/النيلي)،', N'Off-white and sky-blue striped'),
 (N'عاجي × أزرق فاخر', N'Ivory and blue'),
 (N'جملي دافئ (Camel) بتطريز أسود فخم.', N'Warm camel with black embroidery'),
 (N'عاجي دافئ بتطريز بني كلاسيكي.', N'Warm ivory with classic brown embroidery'),
 (N'أسود فاخر بتطريز ذهبي زاهٍ.', N'Black with bright gold embroidery'),
 (N'كحلي داكن بتطريز أزرق فخم دقيق', N'Dark navy with fine blue embroidery'),
 (N'الأسود الملكي والتحديد باللون العنابي (الدم الغزالي)', N'Royal black with burgundy trim'),
 (N'لون رمادي فحمي ممزوج بالأسود', N'Charcoal grey mixed with black'),
 (N'الأبيض الناصع/السكري،', N'Bright white and off-white')
) AS v(NameAr, NameEn) ON c.Name = v.NameAr;

/* Correct the English field that was populated with Arabic by the source import. */
UPDATE dbo.MeasurementDefinitions SET Name = N'Garment length'
WHERE ProductId = (SELECT ProductId FROM dbo.Products WHERE Name = N'Dima Jellaba')
  AND Name = N'الطول' AND NameAr = N'الطول';
COMMIT TRANSACTION;
