using System.Security.Claims;
using IbdaaAtelier.Web.Data;
using IbdaaAtelier.Web.Models.Catalog;
using IbdaaAtelier.Web.Models.Security;
using IbdaaAtelier.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class ProductSetupController(AtelierDbContext db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int productId, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product is null)
            return NotFound();

        var sizes = await db.ProductSizes.AsNoTracking()
            .Where(x => x.ProductId == productId)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.SizeId).ToListAsync(ct);
        var colors = await db.ProductColors.AsNoTracking()
            .Where(x => x.ProductId == productId)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.ColorId).ToListAsync(ct);
        var measurements = await db.MeasurementDefinitions.AsNoTracking()
            .Where(x => x.ProductId == productId || x.CategoryId == product.CategoryId)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.MeasurementId).ToListAsync(ct);

        var sizeIds = sizes.Select(x => x.SizeId).ToList();
        var chart = await db.SizeChartValues.AsNoTracking()
            .Where(x => sizeIds.Contains(x.SizeId))
            .ToListAsync(ct);

        return View(new ProductSetupPage
        {
            Product = product,
            Sizes = sizes,
            Colors = colors,
            Measurements = measurements,
            EffectiveMeasurements = MeasurementFields.Resolve(measurements, productId, product.CategoryId),
            ChartValues = chart
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddColor(int productId, string? name, string? nameEn, string? hexCode,
        int displayOrder, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.ProductId == productId, ct)) return NotFound();
        name = name?.Trim();
        nameEn = nameEn?.Trim();
        hexCode = string.IsNullOrWhiteSpace(hexCode) ? null : hexCode.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 ||
            string.IsNullOrWhiteSpace(nameEn) || nameEn.Length > 100 || displayOrder < 0 ||
            (hexCode is not null && !System.Text.RegularExpressions.Regex.IsMatch(hexCode, "^#[0-9A-F]{6}$")) ||
            await db.ProductColors.AnyAsync(c => c.ProductId == productId && c.Name == name, ct))
        {
            TempData["Error"] = "Enter unique Arabic and English color names and optional #RRGGBB code.";
            return RedirectToAction(nameof(Index), new { productId });
        }
        db.ProductColors.Add(new ProductColor { ProductId = productId, Name = name, NameEn = nameEn,
            HexCode = hexCode, DisplayOrder = displayOrder });
        AddAudit("ProductColor.Create", "Product", productId);
        try { await db.SaveChangesAsync(ct); TempData["Message"] = "Color added."; }
        catch (DbUpdateException) { TempData["Error"] = "Color could not be saved. Check duplicates."; }
        return RedirectToAction(nameof(Index), new { productId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateColorNames(int productId, int colorId, string? name,
        string? nameEn, CancellationToken ct)
    {
        var color = await db.ProductColors.SingleOrDefaultAsync(c => c.ProductId == productId && c.ColorId == colorId, ct);
        if (color is null) return NotFound();
        name = name?.Trim();
        nameEn = nameEn?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 ||
            string.IsNullOrWhiteSpace(nameEn) || nameEn.Length > 100 ||
            await db.ProductColors.AnyAsync(c => c.ProductId == productId && c.ColorId != colorId && c.Name == name, ct))
        {
            TempData["Error"] = "Enter unique Arabic and English color names.";
            return RedirectToAction(nameof(Index), new { productId });
        }
        color.Name = name;
        color.NameEn = nameEn;
        AddAudit("ProductColor.UpdateNames", "Product", productId);
        try { await db.SaveChangesAsync(ct); TempData["Message"] = "Color names saved."; }
        catch (DbUpdateException) { TempData["Error"] = "Color names could not be saved."; }
        return RedirectToAction(nameof(Index), new { productId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleColor(int productId, int colorId, CancellationToken ct)
    {
        var color = await db.ProductColors.SingleOrDefaultAsync(c => c.ProductId == productId && c.ColorId == colorId, ct);
        if (color is null) return NotFound();
        color.IsActive = !color.IsActive;
        AddAudit(color.IsActive ? "ProductColor.Activate" : "ProductColor.Deactivate", "Product", productId);
        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index), new { productId });
    }

    [HttpGet]
    public async Task<IActionResult> Category(int categoryId, CancellationToken ct)
    {
        var category = await db.ProductCategories.AsNoTracking()
            .SingleOrDefaultAsync(c => c.CategoryId == categoryId, ct);
        if (category is null)
            return NotFound();

        var measurements = await db.MeasurementDefinitions.AsNoTracking()
            .Where(x => x.CategoryId == categoryId)
            .OrderBy(x => x.DisplayOrder).ThenBy(x => x.MeasurementId).ToListAsync(ct);

        return View(new CategoryMeasurementPage { Category = category, Measurements = measurements });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSizes(int productId, List<string> names,
        string? customName, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product is null) return NotFound();
        names ??= [];
        if (!string.IsNullOrWhiteSpace(customName)) names.Add(customName);
        var chosen = names.Select(name => name?.Trim() ?? "").ToList();
        var selected = chosen.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (chosen.Any(name => name.Length is < 1 or > 30) || selected.Count != chosen.Count ||
            (product.IsActive && selected.Count == 0))
        {
            TempData["Error"] = "Select unique sizes (up to 30 characters). Deactivate a product before removing its last size.";
            return RedirectToAction(nameof(Index), new { productId });
        }
        var existing = await db.ProductSizes.Where(s => s.ProductId == productId).ToListAsync(ct);
        foreach (var size in existing)
            size.IsActive = selected.Contains(size.Name);
        for (var order = 0; order < chosen.Count; order++)
        {
            var name = chosen[order];
            var size = existing.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (size is null)
                db.ProductSizes.Add(new ProductSize { ProductId = productId, Name = name, DisplayOrder = order });
            else
                size.DisplayOrder = order;
        }
        AddAudit("ProductSizes.Save", "Product", productId);
        try { await db.SaveChangesAsync(ct); TempData["Message"] = "Sizes saved."; }
        catch (DbUpdateException) { TempData["Error"] = "Sizes could not be saved. Check duplicates."; }
        return RedirectToAction(nameof(Index), new { productId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddMeasurement(
        int? productId, int? categoryId, string? name, string? nameAr,
        string? unit, bool isRequired, int displayOrder, CancellationToken ct, string inputType = "number")
    {
        var toProduct = productId is > 0 && categoryId is null;
        var toCategory = categoryId is > 0 && productId is null;
        if (!toProduct && !toCategory)
            return BadRequest();

        var targetId = toProduct ? productId!.Value : categoryId!.Value;
        var redirect = toProduct ? nameof(Index) : nameof(Category);
        object route = toProduct ? new { productId = targetId } : new { categoryId = targetId };
        var targetExists = toProduct ?
            await db.Products.AnyAsync(p => p.ProductId == targetId, ct) :
            await db.ProductCategories.AnyAsync(c => c.CategoryId == targetId, ct);
        if (!targetExists)
            return NotFound();

        name = name?.Trim();
        nameAr = nameAr?.Trim();
        unit = unit?.Trim().ToLowerInvariant();
        inputType = inputType?.Trim().ToLowerInvariant() ?? "number";
        if (inputType == "text") unit = "-";

        var duplicate = await db.MeasurementDefinitions.AnyAsync(x =>
            x.Name == name && x.ProductId == productId && x.CategoryId == categoryId, ct);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 ||
            string.IsNullOrWhiteSpace(nameAr) || nameAr.Length > 100 ||
            (inputType == "number" && unit is not ("cm" or "in")) ||
            inputType is not ("number" or "text") ||
            displayOrder < 0 || duplicate)
        {
            TempData["Error"] = "Provide unique bilingual labels, cm/in unit and valid display order.";
            return RedirectToAction(redirect, route);
        }

        db.MeasurementDefinitions.Add(new MeasurementDefinition
        {
            ProductId = productId,
            CategoryId = categoryId,
            Name = name,
            NameAr = nameAr,
            Unit = unit!,
            InputType = inputType,
            IsRequired = isRequired,
            DisplayOrder = displayOrder
        });
        AddAudit("Measurement.Create", toProduct ? "Product" : "ProductCategory", targetId);

        try
        {
            await db.SaveChangesAsync(ct);
            TempData["Message"] = "Measurement definition added.";
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Measurement definition could not be saved.";
        }
        return RedirectToAction(redirect, route);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleMeasurement(
        int measurementId, int? productId, int? categoryId, CancellationToken ct)
    {
        var measurement = await db.MeasurementDefinitions.SingleOrDefaultAsync(
            x => x.MeasurementId == measurementId, ct);
        if (measurement is null)
            return NotFound();

        var correctProduct = productId is > 0 && categoryId is null && measurement.ProductId == productId;
        var correctCategory = categoryId is > 0 && productId is null && measurement.CategoryId == categoryId;
        if (!correctProduct && !correctCategory)
            return BadRequest();

        measurement.IsActive = !measurement.IsActive;
        AddAudit(measurement.IsActive ? "Measurement.Activate" : "Measurement.Deactivate",
            correctProduct ? "Product" : "ProductCategory", (correctProduct ? productId : categoryId)!.Value);
        await db.SaveChangesAsync(ct);
        TempData["Message"] = "Measurement status updated.";
        return RedirectToAction(correctProduct ? nameof(Index) : nameof(Category),
            correctProduct ? new { productId } : new { categoryId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveChart(
        int productId, int sizeId, int measurementId, decimal value, CancellationToken ct)
    {
        var sizeValid = await db.ProductSizes.AnyAsync(s =>
            s.SizeId == sizeId && s.ProductId == productId && s.IsActive, ct);
        var product = await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product is null)
            return NotFound();

        var measurementValid = await db.MeasurementDefinitions.AnyAsync(m =>
            m.MeasurementId == measurementId && m.IsActive && m.InputType == "number" &&
            (m.ProductId == productId || m.CategoryId == product.CategoryId), ct);
        if (!sizeValid || !measurementValid || value < 0 || value > 9999999.99m ||
            value != decimal.Round(value, 2))
        {
            TempData["Error"] = "Select an active size and applicable measurement with a valid two-decimal value.";
            return RedirectToAction(nameof(Index), new { productId });
        }

        var entry = await db.SizeChartValues.SingleOrDefaultAsync(
            x => x.SizeId == sizeId && x.MeasurementId == measurementId, ct);
        if (entry is null)
            db.SizeChartValues.Add(new SizeChartValue
            {
                SizeId = sizeId,
                MeasurementId = measurementId,
                Value = value
            });
        else
            entry.Value = value;

        AddAudit("SizeChart.Save", "Product", productId);
        try
        {
            await db.SaveChangesAsync(ct);
            TempData["Message"] = "Size chart saved.";
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Size chart could not be saved. Please retry.";
        }
        return RedirectToAction(nameof(Index), new { productId });
    }


    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveChartBulk(int productId,
        List<SizeChartEntryForm> entries, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking()
            .SingleOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product is null) return NotFound();

        entries ??= [];
        var duplicates = entries.GroupBy(e => (e.SizeId, e.MeasurementId))
            .Any(group => group.Count() > 1);
        if (entries.Count is < 1 or > 2000 || duplicates)
        {
            TempData["Error"] = "Invalid size chart entries.";
            return RedirectToAction(nameof(Index), new { productId });
        }

        var sizes = await db.ProductSizes.AsNoTracking()
            .Where(s => s.ProductId == productId && s.IsActive)
            .Select(s => s.SizeId).ToListAsync(ct);
        var definitions = await db.MeasurementDefinitions.AsNoTracking()
            .Where(m => m.ProductId == productId || m.CategoryId == product.CategoryId)
            .ToListAsync(ct);
        var measurements = MeasurementFields.Resolve(definitions, productId, product.CategoryId)
            .Where(m => m.InputType == "number").Select(m => m.MeasurementId).ToList();

        if (entries.Any(e => !sizes.Contains(e.SizeId) || !measurements.Contains(e.MeasurementId) ||
            (e.Value.HasValue && (e.Value.Value < 0 || e.Value.Value > 9999999.99m ||
                e.Value.Value != decimal.Round(e.Value.Value, 2)))))
        {
            TempData["Error"] = "Enter a valid two-decimal value for active sizes and measurements.";
            return RedirectToAction(nameof(Index), new { productId });
        }

        var values = entries.Where(e => e.Value.HasValue).ToList();
        if (values.Count == 0)
        {
            TempData["Message"] = "No size chart changes to save.";
            return RedirectToAction(nameof(Index), new { productId });
        }

        var existing = await db.SizeChartValues
            .Where(v => sizes.Contains(v.SizeId) && measurements.Contains(v.MeasurementId))
            .ToListAsync(ct);
        foreach (var item in values)
        {
            var entry = existing.FirstOrDefault(v => v.SizeId == item.SizeId &&
                v.MeasurementId == item.MeasurementId);
            if (entry is null)
                db.SizeChartValues.Add(new SizeChartValue
                {
                    SizeId = item.SizeId,
                    MeasurementId = item.MeasurementId,
                    Value = item.Value!.Value
                });
            else
                entry.Value = item.Value!.Value;
        }

        AddAudit("SizeChart.Save", "Product", productId);
        try
        {
            await db.SaveChangesAsync(ct);
            TempData["Message"] = "Size chart saved.";
        }
        catch (DbUpdateException)
        {
            TempData["Error"] = "Size chart could not be saved. Please retry.";
        }
        return RedirectToAction(nameof(Index), new { productId });
    }

    private void AddAudit(string action, string entityName, int entityId)
    {
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId > 0 ? userId : null,
            Action = action,
            EntityName = entityName,
            EntityId = entityId
        });
    }
}
