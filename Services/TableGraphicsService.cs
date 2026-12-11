using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Service responsible for rendering spreadsheet tables into Revit Drafting Views, Legend Views, and presentation views.
/// Fully supports Advanced Mapping rules for Line Styles, Text Styles, and update behaviors.
/// </summary>
public sealed class TableGraphicsService
{
    /// <summary>
    /// Creates a genuine Revit ViewDrafting containing table geometry, borders, headers, and text notes.
    /// Supports Advanced Mapping for borders and typography.
    /// </summary>
    public (bool Success, string Message, ViewDrafting? View) CreateTableDraftingView(
        Document? doc,
        string viewName,
        List<List<string>> matrix,
        bool blackAndWhite = false,
        double scale = 1.0,
        string viewType = "Drafting View",
        AdvancedMappingSettings? settings = null,
        List<List<StyledCellData>>? styledMatrix = null)
    {
        if (doc == null)
            return (false, "No active document.", null);

        if (matrix == null || matrix.Count == 0)
            return (false, "No table data available to render.", null);

        try
        {
            // Resolve ViewFamilyType specifically for Drafting
            var vft = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .FirstOrDefault(v => v.ViewFamily == ViewFamily.Drafting);

            if (vft == null)
                return (false, "Drafting View family type not found in this project.", null);

            ElementId textTypeId = ResolveDefaultTextNoteTypeId(doc);
            if (textTypeId == null || textTypeId == ElementId.InvalidElementId)
                return (false, "No TextNoteType found in this project.", null);

            using var trans = new Transaction(doc, $"Create SmartSchedule Drafting View: {viewName}");
            trans.Start();

            var draftingView = ViewDrafting.Create(doc, vft.Id);
            draftingView.Name = EnsureUniqueViewName(doc, viewName);
            if (scale > 0)
            {
                try { draftingView.Scale = (int)scale; } catch { }
            }

            RenderTableGraphics(doc, draftingView, matrix, textTypeId, settings, styledMatrix);

            trans.Commit();

            return (true, $"Created drafting view '{draftingView.Name}' successfully.", draftingView);
        }
        catch (Exception ex)
        {
            return (false, $"Failed to generate drafting view: {ex.Message}", null);
        }
    }

    /// <summary>
    /// Creates a genuine Revit Legend View (ViewType.Legend) containing table geometry, borders, headers, and text notes.
    /// Uses Revit API duplication workflow from an existing Legend View in the project.
    /// </summary>
    public (bool Success, string Message, View? View) CreateTableLegendView(
        Document? doc,
        string viewName,
        List<List<string>> matrix,
        bool blackAndWhite = false,
        double scale = 1.0,
        AdvancedMappingSettings? settings = null,
        List<List<StyledCellData>>? styledMatrix = null)
    {
        if (doc == null)
            return (false, "No active document.", null);

        if (matrix == null || matrix.Count == 0)
            return (false, "No table data available to render.", null);

        try
        {
            var templateLegend = new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .FirstOrDefault(v => v.ViewType == ViewType.Legend && !v.IsTemplate && v.CanViewBeDuplicated(ViewDuplicateOption.Duplicate));

            if (templateLegend == null)
            {
                return (false,
                    "Cannot create Legend View: Revit API limitation requires at least one existing Legend View in the project to duplicate from. Please create a placeholder Legend View in Revit first, or select Drafting View.",
                    null);
            }

            ElementId textTypeId = ResolveDefaultTextNoteTypeId(doc);
            if (textTypeId == null || textTypeId == ElementId.InvalidElementId)
                return (false, "No TextNoteType found in this project.", null);

            using var trans = new Transaction(doc, $"Create SmartSchedule Legend View: {viewName}");
            trans.Start();

            ElementId newLegendId = templateLegend.Duplicate(ViewDuplicateOption.Duplicate);
            var newLegend = doc.GetElement(newLegendId) as View;
            if (newLegend == null || newLegend.ViewType != ViewType.Legend)
            {
                trans.RollBack();
                return (false, "Failed to duplicate source legend view into a genuine Legend View.", null);
            }

            newLegend.Name = EnsureUniqueViewName(doc, viewName);
            if (scale > 0)
            {
                try { newLegend.Scale = (int)scale; } catch { }
            }

            // Clear any elements inherited from the duplicated template legend view
            var existingElements = new FilteredElementCollector(doc, newLegend.Id)
                .WherePasses(new LogicalOrFilter(
                    new ElementClassFilter(typeof(CurveElement)),
                    new ElementClassFilter(typeof(TextNote))))
                .ToElementIds();

            if (existingElements.Count > 0)
            {
                doc.Delete(existingElements);
            }

            // Render table graphics into the genuine Legend View
            RenderTableGraphics(doc, newLegend, matrix, textTypeId, settings, styledMatrix);

            trans.Commit();

            return (true, $"Created legend view '{newLegend.Name}' successfully.", newLegend);
        }
        catch (Exception ex)
        {
            return (false, $"Failed to generate legend view: {ex.Message}", null);
        }
    }

    /// <summary>
    /// Updates an existing drafting view or legend view with new table cell data.
    /// Re-renders all grid lines and text notes from the latest spreadsheet matrix so updates always reflect in Revit.
    /// </summary>
    public (bool Success, string Message) UpdateTableGraphicsView(
        Document doc,
        ElementId viewId,
        List<List<string>> matrix,
        AdvancedMappingSettings? settings = null,
        List<List<StyledCellData>>? styledMatrix = null,
        bool blackAndWhite = false,
        double scale = 1.0)
    {
        if (doc == null || viewId == null || viewId == ElementId.InvalidElementId)
            return (false, "Invalid document or view ID.");

        try
        {
            var view = doc.GetElement(viewId) as View;
            if (view == null)
                return (false, "Managed view was not found in the active project.");

            if (view.ViewType != ViewType.DraftingView && view.ViewType != ViewType.Legend)
                return (false, $"Managed view '{view.Name}' is of type '{view.ViewType}', not a Drafting or Legend view.");

            settings ??= AdvancedMappingSettings.Load();

            using var trans = new Transaction(doc, $"Update SmartSchedule View: {view.Name}");
            trans.Start();

            if (scale > 0)
            {
                try { view.Scale = (int)scale; } catch { }
            }

            // Clear old curves, text notes, and image instances in the view so the updated table renders cleanly
            ClearViewGraphics(doc, view.Id);

            ElementId defaultTextTypeId = ResolveDefaultTextNoteTypeId(doc);
            RenderTableGraphics(doc, view, matrix, defaultTextTypeId, settings, styledMatrix);

            doc.Regenerate();
            trans.Commit();
            return (true, $"Updated {view.ViewType} '{view.Name}' successfully.");
        }
        catch (Exception ex)
        {
            return (false, $"Update failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Creates or updates a Revit view (Drafting View, Legend View, or Schedule View) containing an imported
    /// Image (.png, .jpg, .bmp, .tif), PDF (.pdf), or Excel-table-as-Image.
    /// </summary>
    public (bool Success, string Message, View? View) CreateOrUpdateImageView(
        Document? doc,
        string viewName,
        string viewType,
        string filePath,
        string pageOrRange = "All Pages",
        int dpi = 300,
        bool blackAndWhite = false,
        double scale = 1.0,
        ElementId? existingViewId = null,
        List<List<string>>? excelMatrix = null,
        List<List<StyledCellData>>? styledMatrix = null)
    {
        if (doc == null)
            return (false, "No active Revit document.", null);

        if (doc.IsReadOnly)
            return (false, "The active Revit document is read-only.", null);

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (false, $"Source file not found: {filePath}", null);

        try
        {
            int effectiveDpi = dpi >= 72 && dpi <= 1200 ? dpi : 300;
            bool isPdf = ExcelReaderService.IsPdfFile(filePath);
            bool isExcel = ExcelReaderService.IsExcelFile(filePath);

            // Prepare list of (imageOrPdfPath, pageNumber) items to import
            var pagesToImport = new List<(string Path, int PageNumber, bool IsPdfSource)>();

            if (isPdf)
            {
                int totalPages = ExcelReaderService.GetPdfPageCount(filePath);
                var pageNumbers = ParsePdfPageSelection(pageOrRange, totalPages);
                string cachedPdfPath = CopyToUniqueCacheFile(filePath);
                foreach (int p in pageNumbers)
                {
                    pagesToImport.Add((cachedPdfPath, p, true));
                }
            }
            else if (isExcel)
            {
                if (excelMatrix == null || excelMatrix.Count == 0)
                    return (false, "No spreadsheet data available to render as image.", null);

                string renderedPngPath = RenderMatrixToPngFile(excelMatrix, styledMatrix, effectiveDpi, blackAndWhite);
                pagesToImport.Add((renderedPngPath, 1, false));
            }
            else
            {
                // Standard raster image (.png, .jpg, .jpeg, .bmp, .tif, .tiff)
                string preparedImagePath = PrepareImageFileForImport(filePath, blackAndWhite);
                pagesToImport.Add((preparedImagePath, 1, false));
            }

            using var trans = new Transaction(doc, $"SmartSchedule Import Image/PDF: {viewName}");
            trans.Start();

            View? targetView = null;
            if (existingViewId != null && existingViewId != ElementId.InvalidElementId)
            {
                targetView = doc.GetElement(existingViewId) as View;
            }

            // If target is Schedule View
            if (string.Equals(viewType, "Schedule View", StringComparison.OrdinalIgnoreCase))
            {
                ViewSchedule? schedView = targetView as ViewSchedule;
                if (schedView == null)
                {
                    ElementId catId = ResolveDefaultScheduleCategoryId(doc);
                    if (catId != ElementId.InvalidElementId)
                    {
                        schedView = ViewSchedule.CreateSchedule(doc, catId);
                        schedView.Name = EnsureUniqueViewName(doc, viewName);
                        var fields = schedView.Definition.GetSchedulableFields();
                        if (fields.Count > 0)
                        {
                            schedView.Definition.AddField(fields[0]);
                        }
                    }
                }

                if (schedView != null)
                {
                    var firstPage = pagesToImport[0];
                    var imgId = CreateRevitImageType(doc, firstPage.Path, firstPage.PageNumber, effectiveDpi, firstPage.IsPdfSource);
                    if (imgId != ElementId.InvalidElementId)
                    {
                        try
                        {
                            schedView.Definition.ShowTitle = true;
                            schedView.Definition.ShowHeaders = false;
                            var tableData = schedView.GetTableData();
                            var header = tableData.GetSectionData(SectionType.Header);
                            if (header != null)
                            {
                                while (header.NumberOfRows > 1)
                                    header.RemoveRow(header.FirstRowNumber + header.NumberOfRows - 1);
                                while (header.NumberOfColumns > 1)
                                    header.RemoveColumn(header.FirstColumnNumber + header.NumberOfColumns - 1);

                                header.InsertImage(header.FirstRowNumber, header.FirstColumnNumber, imgId);
                                header.SetRowHeight(header.FirstRowNumber, 1.5);
                                header.SetColumnWidth(header.FirstColumnNumber, 2.0);
                            }
                        }
                        catch { }

                        doc.Regenerate();
                        trans.Commit();
                        return (true, $"Imported '{Path.GetFileName(filePath)}' into Schedule View '{schedView.Name}'.", schedView);
                    }
                }
            }

            // Drafting View or Legend View
            if (targetView == null || (targetView.ViewType != ViewType.DraftingView && targetView.ViewType != ViewType.Legend))
            {
                if (string.Equals(viewType, "Legend View", StringComparison.OrdinalIgnoreCase))
                {
                    var templateLegend = new FilteredElementCollector(doc)
                        .OfClass(typeof(View))
                        .Cast<View>()
                        .FirstOrDefault(v => v.ViewType == ViewType.Legend && !v.IsTemplate && v.CanViewBeDuplicated(ViewDuplicateOption.Duplicate));

                    if (templateLegend != null)
                    {
                        ElementId dupId = templateLegend.Duplicate(ViewDuplicateOption.Duplicate);
                        targetView = doc.GetElement(dupId) as View;
                    }
                }

                if (targetView == null)
                {
                    var vft = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewFamilyType))
                        .Cast<ViewFamilyType>()
                        .FirstOrDefault(v => v.ViewFamily == ViewFamily.Drafting);

                    if (vft == null)
                    {
                        trans.RollBack();
                        return (false, "Drafting View family type not found in this project.", null);
                    }

                    targetView = ViewDrafting.Create(doc, vft.Id);
                }

                targetView.Name = EnsureUniqueViewName(doc, viewName);
            }

            if (scale > 0)
            {
                try { targetView.Scale = (int)scale; } catch { }
            }

            // Clear previous elements in the view before placing updated images/PDF pages
            ClearViewGraphics(doc, targetView.Id);

            double currentY = 0;
            int placedCount = 0;

            foreach (var page in pagesToImport)
            {
                ElementId imageTypeId = CreateRevitImageType(doc, page.Path, page.PageNumber, effectiveDpi, page.IsPdfSource);
                if (imageTypeId == ElementId.InvalidElementId)
                    continue;

                var placementOptions = new ImagePlacementOptions(new XYZ(0, currentY, 0), BoxPlacement.TopLeft);
                var instance = ImageInstance.Create(doc, targetView, imageTypeId, placementOptions);
                if (instance != null)
                {
                    placedCount++;
                    double h = 1.0;
                    try { h = instance.Height; } catch { }
                    currentY -= (h + 0.15);
                }
            }

            if (placedCount == 0)
            {
                trans.RollBack();
                return (false, $"Revit could not import '{Path.GetFileName(filePath)}'. Ensure the file is a valid image or PDF.", null);
            }

            doc.Regenerate();
            trans.Commit();

            string sourceKind = isPdf ? $"PDF ({placedCount} page(s))" : "Image";
            return (true, $"Applied {sourceKind} to '{targetView.Name}' in current Revit model.", targetView);
        }
        catch (Exception ex)
        {
            return (false, $"Failed to import image/PDF into Revit: {ex.Message}", null);
        }
    }

    private static void ClearViewGraphics(Document doc, ElementId viewId)
    {
        var filters = new List<ElementFilter>
        {
            new ElementClassFilter(typeof(CurveElement)),
            new ElementClassFilter(typeof(TextNote)),
            new ElementClassFilter(typeof(ImageInstance))
        };

        var oldIds = new FilteredElementCollector(doc, viewId)
            .WherePasses(new LogicalOrFilter(filters))
            .ToElementIds();

        if (oldIds.Count > 0)
        {
            doc.Delete(oldIds);
        }
    }

    private static ElementId CreateRevitImageType(Document doc, string filePath, int pageNumber, int dpi, bool isPdf)
    {
        var options = new ImageTypeOptions(filePath, false, ImageTypeSource.Import);
        if (isPdf)
        {
            options.PageNumber = Math.Max(1, pageNumber);
            options.Resolution = dpi > 0 ? dpi : 300;
        }

        var imageType = ImageType.Create(doc, options);
        return imageType?.Id ?? ElementId.InvalidElementId;
    }

    private static ElementId ResolveDefaultScheduleCategoryId(Document doc)
    {
        var commonBics = new[]
        {
            BuiltInCategory.OST_Doors,
            BuiltInCategory.OST_GenericModel,
            BuiltInCategory.OST_Rooms,
            BuiltInCategory.OST_Walls
        };

        foreach (var bic in commonBics)
        {
            try
            {
                var c = doc.Settings.Categories.get_Item(bic);
                if (c != null && ViewSchedule.IsValidCategoryForSchedule(c.Id))
                    return c.Id;
            }
            catch { }
        }

        foreach (Category c in doc.Settings.Categories)
        {
            if (ViewSchedule.IsValidCategoryForSchedule(c.Id))
                return c.Id;
        }

        return ElementId.InvalidElementId;
    }

    private static List<int> ParsePdfPageSelection(string pageOrRange, int totalPages)
    {
        var pages = new List<int>();
        int maxPage = Math.Max(1, totalPages);

        if (string.IsNullOrWhiteSpace(pageOrRange) ||
            pageOrRange.Equals("All Pages", StringComparison.OrdinalIgnoreCase) ||
            pageOrRange.Equals("<Used Range>", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 1; i <= maxPage; i++)
                pages.Add(i);
            return pages;
        }

        string cleaned = Regex.Replace(pageOrRange, "Page", "", RegexOptions.IgnoreCase).Trim();

        foreach (var part in cleaned.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string token = part.Trim();
            int dashIdx = token.IndexOf('-');
            if (dashIdx > 0)
            {
                if (int.TryParse(token.Substring(0, dashIdx).Trim(), out int start) &&
                    int.TryParse(token.Substring(dashIdx + 1).Trim(), out int end))
                {
                    start = Math.Max(1, Math.Min(start, maxPage));
                    end = Math.Max(1, Math.Min(end, maxPage));
                    for (int p = Math.Min(start, end); p <= Math.Max(start, end); p++)
                    {
                        if (!pages.Contains(p))
                            pages.Add(p);
                    }
                }
            }
            else if (int.TryParse(token, out int singlePage))
            {
                int p = Math.Max(1, Math.Min(singlePage, maxPage));
                if (!pages.Contains(p))
                    pages.Add(p);
            }
        }

        if (pages.Count == 0)
            pages.Add(1);

        return pages;
    }

    private static string CopyToUniqueCacheFile(string sourcePath)
    {
        string cacheDir = Path.Combine(Path.GetTempPath(), "SmartSchedule", "ImageCache");
        Directory.CreateDirectory(cacheDir);

        string ext = Path.GetExtension(sourcePath);
        string name = Path.GetFileNameWithoutExtension(sourcePath);
        string dest = Path.Combine(cacheDir, $"{name}_{DateTime.UtcNow.Ticks}{ext}");
        File.Copy(sourcePath, dest, overwrite: true);
        return dest;
    }

    private static string PrepareImageFileForImport(string sourcePath, bool blackAndWhite)
    {
        if (!blackAndWhite)
            return CopyToUniqueCacheFile(sourcePath);

        try
        {
            string cacheDir = Path.Combine(Path.GetTempPath(), "SmartSchedule", "ImageCache");
            Directory.CreateDirectory(cacheDir);
            string dest = Path.Combine(cacheDir, $"{Path.GetFileNameWithoutExtension(sourcePath)}_bw_{DateTime.UtcNow.Ticks}.png");

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(sourcePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            var gray = new FormatConvertedBitmap(bmp, PixelFormats.Gray8, null, 0);
            gray.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(gray));
            using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write);
            encoder.Save(fs);

            return dest;
        }
        catch
        {
            return CopyToUniqueCacheFile(sourcePath);
        }
    }

    private static string RenderMatrixToPngFile(
        List<List<string>> matrix,
        List<List<StyledCellData>>? styledMatrix,
        int dpi,
        bool blackAndWhite)
    {
        string cacheDir = Path.Combine(Path.GetTempPath(), "SmartSchedule", "ImageCache");
        Directory.CreateDirectory(cacheDir);
        string dest = Path.Combine(cacheDir, $"TableImage_{DateTime.UtcNow.Ticks}.png");

        int rowCount = matrix.Count;
        int colCount = matrix.Max(r => r.Count);

        double[] colWidthsPx = new double[colCount];
        for (int c = 0; c < colCount; c++)
        {
            int maxChars = 6;
            for (int r = 0; r < rowCount; r++)
            {
                if (c < matrix[r].Count)
                {
                    int len = matrix[r][c]?.Length ?? 0;
                    if (len > maxChars) maxChars = len;
                }
            }
            colWidthsPx[c] = Math.Min(360, Math.Max(70, maxChars * 8.5 + 18));
        }

        double rowHeightPx = 28;
        double totalWidthPx = colWidthsPx.Sum();
        double totalHeightPx = rowCount * rowHeightPx;

        double scaleFactor = Math.Max(1.0, dpi / 96.0);
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(totalWidthPx * scaleFactor));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(totalHeightPx * scaleFactor));

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, totalWidthPx, totalHeightPx));

            var headerBrush = blackAndWhite
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(235, 235, 235))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
            var borderPen = new Pen(Brushes.Black, 1.0);
            var headerPen = new Pen(Brushes.Black, 1.5);

            for (int r = 0; r < rowCount; r++)
            {
                double y = r * rowHeightPx;
                double x = 0;

                for (int c = 0; c < colCount; c++)
                {
                    double w = colWidthsPx[c];
                    var cellRect = new System.Windows.Rect(x, y, w, rowHeightPx);

                    if (r == 0)
                    {
                        dc.DrawRectangle(headerBrush, borderPen, cellRect);
                    }
                    else
                    {
                        dc.DrawRectangle(Brushes.Transparent, borderPen, cellRect);
                    }

                    string text = c < matrix[r].Count ? (matrix[r][c]?.Trim() ?? string.Empty) : string.Empty;
                    if (!string.IsNullOrEmpty(text))
                    {
                        StyledCellData? sc = (styledMatrix != null && r < styledMatrix.Count && c < styledMatrix[r].Count)
                            ? styledMatrix[r][c]
                            : null;

                        bool isBold = (r == 0) || (sc?.IsBold ?? false);
                        bool isItalic = sc?.IsItalic ?? false;

                        var typeface = new Typeface(
                            new FontFamily("Segoe UI"),
                            isItalic ? FontStyles.Italic : FontStyles.Normal,
                            isBold ? FontWeights.Bold : FontWeights.Normal,
                            FontStretches.Normal);

                        var ft = new System.Windows.Media.FormattedText(
                            text,
                            CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight,
                            typeface,
                            12.0,
                            Brushes.Black,
                            scaleFactor)
                        {
                            MaxTextWidth = Math.Max(10, w - 12),
                            MaxTextHeight = rowHeightPx - 4,
                            Trimming = TextTrimming.CharacterEllipsis
                        };

                        double textX = x + 6;
                        if (sc != null && string.Equals(sc.HorizontalAlignment, "Center", StringComparison.OrdinalIgnoreCase))
                            ft.TextAlignment = TextAlignment.Center;
                        else if (sc != null && string.Equals(sc.HorizontalAlignment, "Right", StringComparison.OrdinalIgnoreCase))
                            ft.TextAlignment = TextAlignment.Right;

                        double textY = y + (rowHeightPx - ft.Height) / 2.0;
                        dc.DrawText(ft, new System.Windows.Point(textX, textY));
                    }

                    x += w;
                }
            }

            dc.DrawRectangle(Brushes.Transparent, headerPen, new System.Windows.Rect(0, 0, totalWidthPx, totalHeightPx));
        }

        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, 96.0 * scaleFactor, 96.0 * scaleFactor, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write))
        {
            encoder.Save(fs);
        }

        return dest;
    }

    /// <summary>
    /// Updates an existing drafting view with new table cell data (backwards-compatible overload).
    /// </summary>
    public (bool Success, string Message) UpdateTableDraftingView(
        Document doc,
        ElementId viewId,
        List<List<string>> matrix)
    {
        return UpdateTableGraphicsView(doc, viewId, matrix);
    }

    /// <summary>
    /// Renders grid borders and text notes into any 2D Revit view (ViewDrafting or Legend View).
    /// Dynamically applies Line Style and Text Style mappings when UseAdvancedMapping is enabled.
    /// </summary>
    private void RenderTableGraphics(
        Document doc,
        View view,
        List<List<string>> matrix,
        ElementId defaultTextTypeId,
        AdvancedMappingSettings? settings = null,
        List<List<StyledCellData>>? styledMatrix = null)
    {
        settings ??= AdvancedMappingSettings.Load();
        bool useAdvanced = settings.UseAdvancedMapping;

        int rowCount = matrix.Count;
        int colCount = matrix.Max(r => r.Count);
        double scaleMult = Math.Max(1, view.Scale);

        // Use exact Excel column widths (in paper feet) scaled by the view scale
        double[] colWidths = new double[colCount];
        for (int c = 0; c < colCount; c++)
        {
            double? excelWidthFt = (styledMatrix != null && styledMatrix.Count > 0 && c < styledMatrix[0].Count && styledMatrix[0][c].ColumnWidthFeet > 0)
                ? styledMatrix[0][c].ColumnWidthFeet
                : null;

            if (excelWidthFt.HasValue)
            {
                colWidths[c] = excelWidthFt.Value * scaleMult;
            }
            else
            {
                int maxChars = 6;
                for (int r = 0; r < rowCount; r++)
                {
                    if (c < matrix[r].Count)
                    {
                        int len = matrix[r][c]?.Length ?? 0;
                        if (len > maxChars) maxChars = len;
                    }
                }
                colWidths[c] = Math.Min(0.65, Math.Max(0.045, maxChars * 0.0061 + 0.008)) * scaleMult;
            }
        }

        // Use exact Excel row heights (in paper feet) scaled by the view scale
        double[] rowHeights = new double[rowCount];
        double[] rowTopY = new double[rowCount + 1];
        rowTopY[0] = 0;
        for (int r = 0; r < rowCount; r++)
        {
            double excelRowFt = (styledMatrix != null && r < styledMatrix.Count && styledMatrix[r].Count > 0 && styledMatrix[r][0].RowHeightFeet > 0)
                ? styledMatrix[r][0].RowHeightFeet
                : 0.018;
            rowHeights[r] = excelRowFt * scaleMult;
            rowTopY[r + 1] = rowTopY[r] - rowHeights[r];
        }

        double tableWidth = colWidths.Sum();
        double tableHeight = Math.Abs(rowTopY[rowCount]);

        // Pre-resolve line styles if advanced mapping is enabled
        GraphicsStyle? gsOuter = null;
        GraphicsStyle? gsHeader = null;
        GraphicsStyle? gsInterior = null;
        bool drawOuter = true;
        bool drawHeader = true;
        bool drawInterior = true;
        bool isHeaderDouble = false;

        if (useAdvanced)
        {
            var mOuter = settings.LineStyleMappings.FirstOrDefault(m => m.ExcelLineStyle.Equals("Thick", StringComparison.OrdinalIgnoreCase))
                         ?? settings.LineStyleMappings.FirstOrDefault(m => m.ExcelLineStyle.Equals("Medium", StringComparison.OrdinalIgnoreCase));
            var mHeader = settings.LineStyleMappings.FirstOrDefault(m => m.ExcelLineStyle.Equals("Medium", StringComparison.OrdinalIgnoreCase))
                          ?? settings.LineStyleMappings.FirstOrDefault(m => m.ExcelLineStyle.Equals("Double", StringComparison.OrdinalIgnoreCase));
            var mInterior = settings.LineStyleMappings.FirstOrDefault(m => m.ExcelLineStyle.Contains("Thin"));

            if (mOuter != null)
            {
                drawOuter = !mOuter.RevitLineStyle.StartsWith("[None", StringComparison.OrdinalIgnoreCase);
                gsOuter = ResolveGraphicsStyle(doc, mOuter.RevitLineStyle);
            }
            if (mHeader != null)
            {
                drawHeader = !mHeader.RevitLineStyle.StartsWith("[None", StringComparison.OrdinalIgnoreCase);
                gsHeader = ResolveGraphicsStyle(doc, mHeader.RevitLineStyle);
                isHeaderDouble = mHeader.ExcelLineStyle.Equals("Double", StringComparison.OrdinalIgnoreCase) ||
                                 mHeader.RevitLineStyle.IndexOf("Double", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            if (mInterior != null)
            {
                drawInterior = !mInterior.RevitLineStyle.StartsWith("[None", StringComparison.OrdinalIgnoreCase);
                gsInterior = ResolveGraphicsStyle(doc, mInterior.RevitLineStyle);
            }
        }

        // Draw horizontal grid lines
        double minCurveTolerance = doc.Application.ShortCurveTolerance;
        for (int r = 0; r <= rowCount; r++)
        {
            double y = rowTopY[r];
            var p1 = new XYZ(0, y, 0);
            var p2 = new XYZ(tableWidth, y, 0);
            if (p1.DistanceTo(p2) > minCurveTolerance)
            {
                bool shouldDraw = true;
                GraphicsStyle? targetGs = null;

                if (useAdvanced)
                {
                    if (r == 0 || r == rowCount)
                    {
                        shouldDraw = drawOuter;
                        targetGs = gsOuter;
                    }
                    else if (r == 1)
                    {
                        shouldDraw = drawHeader;
                        targetGs = gsHeader;
                    }
                    else
                    {
                        shouldDraw = drawInterior;
                        targetGs = gsInterior;
                    }
                }

                if (shouldDraw)
                {
                    var line = Line.CreateBound(p1, p2);
                    var curve = doc.Create.NewDetailCurve(view, line);
                    if (targetGs != null)
                    {
                        try { curve.LineStyle = targetGs; } catch { }
                    }

                    if (r == 1 && isHeaderDouble)
                    {
                        // Render double line with small offset
                        var p1b = new XYZ(0, y - 0.008, 0);
                        var p2b = new XYZ(tableWidth, y - 0.008, 0);
                        var lineB = Line.CreateBound(p1b, p2b);
                        var curveB = doc.Create.NewDetailCurve(view, lineB);
                        if (targetGs != null)
                        {
                            try { curveB.LineStyle = targetGs; } catch { }
                        }
                    }
                }
            }
        }

        // Draw vertical grid lines
        double currentX = 0;
        for (int c = 0; c <= colCount; c++)
        {
            var p1 = new XYZ(currentX, 0, 0);
            var p2 = new XYZ(currentX, -tableHeight, 0);
            if (p1.DistanceTo(p2) > minCurveTolerance)
            {
                bool shouldDraw = true;
                GraphicsStyle? targetGs = null;

                if (useAdvanced)
                {
                    if (c == 0 || c == colCount)
                    {
                        shouldDraw = drawOuter;
                        targetGs = gsOuter;
                    }
                    else
                    {
                        shouldDraw = drawInterior;
                        targetGs = gsInterior;
                    }
                }

                if (shouldDraw)
                {
                    var line = Line.CreateBound(p1, p2);
                    var curve = doc.Create.NewDetailCurve(view, line);
                    if (targetGs != null)
                    {
                        try { curve.LineStyle = targetGs; } catch { }
                    }
                }
            }

            if (c < colCount)
            {
                currentX += colWidths[c];
            }
        }

        // Text note types cache
        var textTypeCache = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);

        // Place cell text notes
        for (int r = 0; r < rowCount; r++)
        {
            double cellX = 0;
            double cellY = rowTopY[r] - (rowHeights[r] * 0.18); // text baseline

            for (int c = 0; c < colCount; c++)
            {
                if (c < matrix[r].Count)
                {
                    string text = matrix[r][c]?.Trim() ?? string.Empty;
                    if (!string.IsNullOrEmpty(text))
                    {
                        ElementId cellTypeId = defaultTextTypeId;
                        var horizAlign = HorizontalTextAlignment.Left;
                        double padX = 0.004 * scaleMult;
                        double xOffset = padX;

                        StyledCellData? sc = null;
                        if (styledMatrix != null && r < styledMatrix.Count && c < styledMatrix[r].Count)
                        {
                            sc = styledMatrix[r][c];
                        }

                        if (sc != null && (!useAdvanced || settings.PreserveHorizontalAlignment))
                        {
                            if (sc.HorizontalAlignment.Equals("Center", StringComparison.OrdinalIgnoreCase))
                            {
                                horizAlign = HorizontalTextAlignment.Center;
                                xOffset = colWidths[c] / 2.0;
                            }
                            else if (sc.HorizontalAlignment.Equals("Right", StringComparison.OrdinalIgnoreCase))
                            {
                                horizAlign = HorizontalTextAlignment.Right;
                                xOffset = Math.Max(padX, colWidths[c] - padX);
                            }
                        }

                        if (useAdvanced)
                        {
                            // Match Text Style mapping
                            TextStyleMappingItem? matchedMapping = null;
                            if (r == 0 || (sc != null && sc.IsHeader))
                            {
                                matchedMapping = settings.TextStyleMappings.FirstOrDefault(m => m.ExcelTextStyle.IndexOf("Header", StringComparison.OrdinalIgnoreCase) >= 0);
                            }
                            else if (sc != null && sc.IsBold)
                            {
                                matchedMapping = settings.TextStyleMappings.FirstOrDefault(m => m.ExcelTextStyle.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0);
                            }
                            else if (sc != null && sc.IsItalic)
                            {
                                matchedMapping = settings.TextStyleMappings.FirstOrDefault(m => m.ExcelTextStyle.IndexOf("Italic", StringComparison.OrdinalIgnoreCase) >= 0);
                            }
                            else
                            {
                                matchedMapping = settings.TextStyleMappings.FirstOrDefault(m => m.ExcelTextStyle.IndexOf("Standard", StringComparison.OrdinalIgnoreCase) >= 0);
                            }

                            string targetTypeName = matchedMapping?.RevitTextType ?? string.Empty;
                            if (!string.IsNullOrWhiteSpace(targetTypeName) && !targetTypeName.StartsWith("<Default", StringComparison.OrdinalIgnoreCase))
                            {
                                if (!textTypeCache.TryGetValue(targetTypeName, out var cachedId) || cachedId == null)
                                {
                                    cellTypeId = ResolveTextNoteTypeId(doc, targetTypeName);
                                    textTypeCache[targetTypeName] = cellTypeId;
                                }
                                else
                                {
                                    cellTypeId = cachedId;
                                }
                            }
                        }

                        var textOrigin = new XYZ(cellX + xOffset, cellY, 0);
                        try
                        {
                            var textOptions = new TextNoteOptions(cellTypeId)
                            {
                                HorizontalAlignment = horizAlign
                            };
                            TextNote.Create(doc, view.Id, textOrigin, text, textOptions);
                        }
                        catch
                        {
                            try { TextNote.Create(doc, view.Id, textOrigin, text, defaultTextTypeId); } catch { }
                        }
                    }
                }
                cellX += colWidths[c];
            }
        }
    }

    private static GraphicsStyle? ResolveGraphicsStyle(Document doc, string styleName)
    {
        if (string.IsNullOrWhiteSpace(styleName) || styleName.StartsWith("[None", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            var linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            if (linesCat != null)
            {
                string clean = styleName.Trim('<', '>').Trim();
                foreach (Category subCat in linesCat.SubCategories)
                {
                    string subCatClean = subCat.Name.Trim('<', '>').Trim();
                    if (string.Equals(subCat.Name, styleName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(subCatClean, clean, StringComparison.OrdinalIgnoreCase))
                    {
                        return subCat.GetGraphicsStyle(GraphicsStyleType.Projection);
                    }
                }
            }
        }
        catch { }

        return null;
    }

    private static ElementId ResolveTextNoteTypeId(Document doc, string typeName)
    {
        if (!string.IsNullOrWhiteSpace(typeName) && !typeName.StartsWith("<Default", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var textType = new FilteredElementCollector(doc)
                    .OfClass(typeof(TextNoteType))
                    .Cast<TextNoteType>()
                    .FirstOrDefault(t => string.Equals(t.Name, typeName, StringComparison.OrdinalIgnoreCase));

                if (textType != null)
                    return textType.Id;
            }
            catch { }
        }

        return ResolveDefaultTextNoteTypeId(doc);
    }

    private static ElementId ResolveDefaultTextNoteTypeId(Document doc)
    {
        ElementId textTypeId = ElementId.InvalidElementId;
        try
        {
            textTypeId = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
        }
        catch { }

        if (textTypeId == null || textTypeId == ElementId.InvalidElementId)
        {
            textTypeId = new FilteredElementCollector(doc)
                .OfClass(typeof(TextNoteType))
                .FirstElementId();
        }

        return textTypeId;
    }

    private string EnsureUniqueViewName(Document doc, string baseName)
    {
        string candidate = baseName;
        int counter = 1;

        var existingNames = new FilteredElementCollector(doc)
            .OfClass(typeof(View))
            .Cast<View>()
            .Select(v => v.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        while (existingNames.Contains(candidate))
        {
            candidate = $"{baseName} ({++counter})";
        }

        return candidate;
    }
}
