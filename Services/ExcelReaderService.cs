using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Service responsible for reading and parsing Excel spreadsheets (.xlsx, .xlsm, .csv)
/// and inspecting PDF / Image source files.
/// </summary>
public sealed class ExcelReaderService
{
    private static readonly HashSet<string> ExcelExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xlsx", ".xlsm", ".csv"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"
    };

    private static readonly HashSet<string> PdfExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf"
    };

    public static bool IsExcelFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        return ExcelExtensions.Contains(Path.GetExtension(filePath));
    }

    public static bool IsImageFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        return ImageExtensions.Contains(Path.GetExtension(filePath));
    }

    public static bool IsPdfFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        return PdfExtensions.Contains(Path.GetExtension(filePath));
    }

    public static bool IsSupportedSourceFile(string? filePath)
    {
        return IsExcelFile(filePath) || IsImageFile(filePath) || IsPdfFile(filePath);
    }

    public static string GetSourceType(string? filePath)
    {
        if (IsPdfFile(filePath)) return "PDF";
        if (IsImageFile(filePath)) return "Image";
        return "Excel";
    }

    /// <summary>
    /// Counts the number of pages in a PDF file without requiring external PDF libraries.
    /// </summary>
    public static int GetPdfPageCount(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return 1;

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.Latin1);
            string content = sr.ReadToEnd();

            // Count "/Type /Page" (excluding "/Type /Pages")
            var matches = Regex.Matches(content, @"/Type\s*/Page\b");
            if (matches.Count > 0)
                return matches.Count;

            var countMatch = Regex.Match(content, @"/Count\s+(\d+)");
            if (countMatch.Success && int.TryParse(countMatch.Groups[1].Value, out int parsed) && parsed > 0)
                return parsed;
        }
        catch
        {
            // Fallback to 1 page if locked or unreadable
        }

        return 1;
    }

    /// <summary>
    /// Inspects an Excel, CSV, PDF, or Image file and retrieves sheet/page and range metadata.
    /// </summary>
    public ExcelSourceFile InspectFile(string filePath)
    {
        var fileInfo = new FileInfo(filePath);
        var source = new ExcelSourceFile
        {
            FilePath = filePath,
            FileName = fileInfo.Name,
            FileExtension = fileInfo.Extension.ToLowerInvariant(),
            FileSizeBytes = fileInfo.Exists ? fileInfo.Length : 0,
            LastModified = fileInfo.Exists ? fileInfo.LastWriteTime : DateTime.MinValue,
            IsValid = fileInfo.Exists
        };

        if (!fileInfo.Exists)
        {
            source.IsValid = false;
            source.ValidationMessage = "File does not exist or is inaccessible.";
            source.Status = "Missing";
            return source;
        }

        try
        {
            if (IsImageFile(filePath))
            {
                var sheetInfo = new ExcelWorksheetInfo
                {
                    SheetName = "Image",
                    SheetIndex = 1,
                    HasData = true,
                    RowCount = 1,
                    ColumnCount = 1,
                    UsedRangeAddress = "<Full Image>"
                };
                sheetInfo.NamedRanges.Add("<Full Image>");
                source.Worksheets.Add(sheetInfo);
                source.WorksheetCount = 1;
                source.IsValid = true;
                source.ValidationMessage = "Ready (Image file)";
                source.Status = "Loaded";
                return source;
            }

            if (IsPdfFile(filePath))
            {
                int pageCount = GetPdfPageCount(filePath);
                var sheetInfo = new ExcelWorksheetInfo
                {
                    SheetName = "PDF Document",
                    SheetIndex = 1,
                    HasData = true,
                    RowCount = pageCount,
                    ColumnCount = 1,
                    UsedRangeAddress = "All Pages"
                };
                sheetInfo.NamedRanges.Add("All Pages");
                for (int p = 1; p <= pageCount; p++)
                {
                    sheetInfo.NamedRanges.Add($"Page {p}");
                }

                source.Worksheets.Add(sheetInfo);
                source.WorksheetCount = 1;
                source.IsValid = true;
                source.ValidationMessage = $"Ready (PDF, {pageCount} page(s))";
                source.Status = "Loaded";
                return source;
            }

            if (string.Equals(source.FileExtension, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                var csvMatrix = ReadCsvMatrix(filePath);
                var sheetInfo = new ExcelWorksheetInfo
                {
                    SheetName = Path.GetFileNameWithoutExtension(filePath),
                    SheetIndex = 1,
                    HasData = csvMatrix.Count > 0,
                    RowCount = csvMatrix.Count,
                    ColumnCount = csvMatrix.Count > 0 ? csvMatrix.Max(r => r.Count) : 0,
                    UsedRangeAddress = "A1"
                };
                source.Worksheets.Add(sheetInfo);
                source.WorksheetCount = 1;
                source.IsValid = true;
                source.ValidationMessage = $"Ready (CSV, {sheetInfo.RowCount} rows)";
                source.Status = "Loaded";
                return source;
            }

            using var workbook = OpenWorkbookSafely(filePath);
            source.WorksheetCount = workbook.Worksheets.Count;

            foreach (var sheet in workbook.Worksheets)
            {
                var sheetInfo = new ExcelWorksheetInfo
                {
                    SheetName = sheet.Name,
                    SheetIndex = sheet.Position
                };

                var usedRange = sheet.RangeUsed();
                if (usedRange != null)
                {
                    sheetInfo.HasData = true;
                    sheetInfo.RowCount = usedRange.RowCount();
                    sheetInfo.ColumnCount = usedRange.ColumnCount();
                    sheetInfo.UsedRangeAddress = usedRange.RangeAddress.ToString() ?? "A1";
                }
                else
                {
                    sheetInfo.HasData = false;
                    sheetInfo.RowCount = 0;
                    sheetInfo.ColumnCount = 0;
                    sheetInfo.UsedRangeAddress = "A1";
                }

                // Discover named ranges / defined names
                try
                {
                    foreach (var dn in sheet.DefinedNames)
                    {
                        if (!string.IsNullOrWhiteSpace(dn.Name))
                        {
                            sheetInfo.NamedRanges.Add(dn.Name);
                        }
                    }
                }
                catch
                {
                    // Ignore corrupted defined name definitions
                }

                source.Worksheets.Add(sheetInfo);
            }

            source.IsValid = true;
            source.ValidationMessage = $"Ready ({source.WorksheetCount} worksheets found)";
            source.Status = "Loaded";
        }
        catch (Exception ex)
        {
            source.IsValid = false;
            source.ValidationMessage = $"Error parsing file: {ex.Message}";
            source.Status = "Error";
        }

        return source;
    }

    /// <summary>
    /// Reads tabular preview data from a specific sheet and range in an Excel file.
    /// </summary>
    public SpreadsheetPreviewData ReadPreview(string filePath, string worksheetName, string rangeSelection = "<Used Range>")
    {
        var preview = new SpreadsheetPreviewData
        {
            SheetName = worksheetName,
            RangeAddress = rangeSelection
        };

        if (!File.Exists(filePath))
        {
            return preview;
        }

        try
        {
            if (string.Equals(Path.GetExtension(filePath), ".csv", StringComparison.OrdinalIgnoreCase))
            {
                var csvMatrix = ReadCsvMatrix(filePath);
                if (csvMatrix.Count == 0)
                    return preview;

                int csvRows = csvMatrix.Count;
                int csvCols = csvMatrix.Max(r => r.Count);
                preview.TotalRows = csvRows;
                preview.TotalColumns = csvCols;

                var csvDt = new DataTable();
                for (int col = 0; col < csvCols; col++)
                {
                    string colHeader = col < csvMatrix[0].Count ? (csvMatrix[0][col]?.Trim() ?? string.Empty) : string.Empty;
                    if (string.IsNullOrEmpty(colHeader))
                        colHeader = $"Column {col + 1}";

                    string uniqueColName = colHeader;
                    int counter = 1;
                    while (csvDt.Columns.Contains(uniqueColName))
                    {
                        uniqueColName = $"{colHeader}_{++counter}";
                    }

                    csvDt.Columns.Add(uniqueColName, typeof(string));
                    preview.ColumnNames.Add(uniqueColName);
                }

                for (int r = 1; r < csvRows; r++)
                {
                    var dr = csvDt.NewRow();
                    for (int c = 0; c < csvCols; c++)
                    {
                        dr[c] = c < csvMatrix[r].Count ? (csvMatrix[r][c] ?? string.Empty) : string.Empty;
                    }
                    csvDt.Rows.Add(dr);
                }

                preview.DataTable = csvDt;
                preview.OriginalDataTable = csvDt.Copy();
                return preview;
            }

            using var workbook = OpenWorkbookSafely(filePath);
            var sheet = string.IsNullOrEmpty(worksheetName)
                ? workbook.Worksheets.FirstOrDefault()
                : workbook.Worksheets.FirstOrDefault(w => string.Equals(w.Name, worksheetName, StringComparison.OrdinalIgnoreCase))
                  ?? workbook.Worksheets.FirstOrDefault();

            if (sheet == null)
                return preview;

            IXLRange? targetRange = null;

            if (!string.IsNullOrEmpty(rangeSelection) && !rangeSelection.Equals("<Used Range>", StringComparison.OrdinalIgnoreCase))
            {
                // Check defined names first
                var definedName = sheet.DefinedNames.FirstOrDefault(dn => string.Equals(dn.Name, rangeSelection, StringComparison.OrdinalIgnoreCase));
                if (definedName != null && definedName.Ranges.Any())
                {
                    targetRange = definedName.Ranges.First();
                }
                else
                {
                    try
                    {
                        targetRange = sheet.Range(rangeSelection);
                    }
                    catch
                    {
                        targetRange = sheet.RangeUsed();
                    }
                }
            }

            targetRange ??= sheet.RangeUsed();

            if (targetRange == null)
            {
                return preview;
            }

            preview.RangeAddress = targetRange.RangeAddress.ToString() ?? string.Empty;
            int rowCount = targetRange.RowCount();
            int colCount = targetRange.ColumnCount();

            preview.TotalRows = rowCount;
            preview.TotalColumns = colCount;

            var dt = new DataTable();

            // First row treated as headers
            var firstRow = targetRange.Row(1);
            for (int col = 1; col <= colCount; col++)
            {
                var cell = firstRow.Cell(col);
                string colHeader = cell.GetString()?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(colHeader))
                {
                    colHeader = $"Column {col}";
                }

                // Ensure unique column names in DataTable
                string uniqueColName = colHeader;
                int counter = 1;
                while (dt.Columns.Contains(uniqueColName))
                {
                    uniqueColName = $"{colHeader}_{++counter}";
                }

                dt.Columns.Add(uniqueColName, typeof(string));
                preview.ColumnNames.Add(uniqueColName);
            }

            // Read all data rows. Preview virtualization keeps the UI responsive; truncating
            // here silently destroys rows and is the cause of large-import update failures.
            for (int r = 2; r <= rowCount; r++)
            {
                var row = targetRange.Row(r);
                var dr = dt.NewRow();
                for (int c = 1; c <= colCount; c++)
                {
                    var cell = row.Cell(c);
                    dr[c - 1] = cell.GetString() ?? string.Empty;
                }
                dt.Rows.Add(dr);
            }

            preview.DataTable = dt;
            preview.OriginalDataTable = dt.Copy();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to read Excel preview: {ex.Message}");
        }

        return preview;
    }

    /// <summary>
    /// Reads full cell matrix data including text for table graphics creation.
    /// Supports optional AdvancedMappingSettings for empty cell and numeric formatting.
    /// </summary>
    public List<List<string>> ReadCellMatrix(
        string filePath,
        string worksheetName,
        string rangeSelection = "<Used Range>",
        AdvancedMappingSettings? settings = null)
    {
        var (matrix, _) = ReadStyledCellMatrix(filePath, worksheetName, rangeSelection, settings);
        return matrix;
    }

    /// <summary>
    /// Reads both plain text matrix and rich StyledCellData matrix for advanced line and text style mapping.
    /// </summary>
    public (List<List<string>> Matrix, List<List<StyledCellData>> StyledMatrix) ReadStyledCellMatrix(
        string filePath,
        string worksheetName,
        string rangeSelection = "<Used Range>",
        AdvancedMappingSettings? settings = null)
    {
        var rows = new List<List<string>>();
        var styledRows = new List<List<StyledCellData>>();

        if (!File.Exists(filePath))
            return (rows, styledRows);

        try
        {
            if (string.Equals(Path.GetExtension(filePath), ".csv", StringComparison.OrdinalIgnoreCase))
            {
                var csvMatrix = ReadCsvMatrix(filePath);
                for (int r = 0; r < csvMatrix.Count; r++)
                {
                    var rowData = new List<string>();
                    var styledRowData = new List<StyledCellData>();
                    for (int c = 0; c < csvMatrix[r].Count; c++)
                    {
                        string text = csvMatrix[r][c] ?? string.Empty;
                        rowData.Add(text);
                        styledRowData.Add(new StyledCellData
                        {
                            Text = text,
                            IsHeader = (r == 0),
                            IsBold = (r == 0)
                        });
                    }
                    rows.Add(rowData);
                    styledRows.Add(styledRowData);
                }
                return (rows, styledRows);
            }

            using var workbook = OpenWorkbookSafely(filePath);
            var sheet = string.IsNullOrEmpty(worksheetName)
                ? workbook.Worksheets.FirstOrDefault()
                : workbook.Worksheets.FirstOrDefault(w => string.Equals(w.Name, worksheetName, StringComparison.OrdinalIgnoreCase))
                  ?? workbook.Worksheets.FirstOrDefault();

            if (sheet == null)
                return (rows, styledRows);

            IXLRange? targetRange = null;
            if (!string.IsNullOrEmpty(rangeSelection) && !rangeSelection.Equals("<Used Range>", StringComparison.OrdinalIgnoreCase))
            {
                var dn = sheet.DefinedNames.FirstOrDefault(n => string.Equals(n.Name, rangeSelection, StringComparison.OrdinalIgnoreCase));
                if (dn != null && dn.Ranges.Any())
                {
                    targetRange = dn.Ranges.First();
                }
                else
                {
                    try { targetRange = sheet.Range(rangeSelection); } catch { targetRange = sheet.RangeUsed(); }
                }
            }
            targetRange ??= sheet.RangeUsed();

            if (targetRange == null)
                return (rows, styledRows);

            int rowCount = targetRange.RowCount();
            int colCount = targetRange.ColumnCount();
            int startAbsRow = targetRange.FirstRow().RowNumber();
            int startAbsCol = targetRange.FirstColumn().ColumnNumber();

            // Pre-extract Excel column widths in Revit paper feet (1 Excel char unit ≈ 7px @ 96dpi ≈ 0.0061 ft)
            double[] colWidthsFeet = new double[colCount];
            for (int c = 1; c <= colCount; c++)
            {
                int absCol = startAbsCol + c - 1;
                double xlColWidth = 8.43;
                try
                {
                    double w = sheet.Column(absCol).Width;
                    if (w > 0) xlColWidth = w;
                    else if (sheet.ColumnWidth > 0) xlColWidth = sheet.ColumnWidth;
                }
                catch { }

                // If column was left at Excel default (~8.43) but contains longer text, auto-fit proportionally
                if (xlColWidth <= 9.0)
                {
                    int maxLen = 4;
                    for (int r = 1; r <= Math.Min(rowCount, 100); r++)
                    {
                        try
                        {
                            int len = targetRange.Row(r).Cell(c).GetString()?.Trim().Length ?? 0;
                            if (len > maxLen) maxLen = len;
                        }
                        catch { }
                    }
                    if (maxLen > 9)
                    {
                        xlColWidth = Math.Min(65.0, maxLen * 1.05 + 2.0);
                    }
                }

                // Convert Excel char width to Revit sheet feet (clamped to [0.035 ft (~10.5mm), 0.85 ft (~260mm)])
                colWidthsFeet[c - 1] = Math.Min(0.85, Math.Max(0.035, xlColWidth * 0.0061 + 0.006));
            }

            // Pre-collect merged ranges within the target range
            var mergedRanges = sheet.MergedRanges.ToList();

            for (int r = 1; r <= rowCount; r++)
            {
                int absRow = startAbsRow + r - 1;
                double xlRowHeightPt = 15.0;
                try
                {
                    double h = sheet.Row(absRow).Height;
                    if (h > 0) xlRowHeightPt = h;
                    else if (sheet.RowHeight > 0) xlRowHeightPt = sheet.RowHeight;
                }
                catch { }

                // 1 point = 1/72 inch = 1/864 foot (clamped to [0.016 ft (~4.9mm), 0.15 ft (~45mm)])
                double rowHeightFeet = Math.Min(0.15, Math.Max(0.016, xlRowHeightPt / 864.0));

                var rowData = new List<string>();
                var styledRowData = new List<StyledCellData>();
                var row = targetRange.Row(r);

                for (int c = 1; c <= colCount; c++)
                {
                    int absCol = startAbsCol + c - 1;
                    var cell = row.Cell(c);
                    string text = ExtractCellText(cell, settings);
                    rowData.Add(text);

                    var (hasBg, bgR, bgG, bgB) = ExtractFillColor(cell, workbook);
                    var (hasFg, fgR, fgG, fgB) = ExtractFontColor(cell, workbook);

                    bool isMerged = false;
                    bool isMergeOrigin = false;
                    int mergeRowSpan = 1;
                    int mergeColSpan = 1;

                    if (mergedRanges.Count > 0 && cell.IsMerged())
                    {
                        isMerged = true;
                        var mr = mergedRanges.FirstOrDefault(m => m.Contains(cell));
                        if (mr != null)
                        {
                            int mrFirstRow = mr.FirstRow().RowNumber();
                            int mrFirstCol = mr.FirstColumn().ColumnNumber();
                            if (absRow == mrFirstRow && absCol == mrFirstCol)
                            {
                                isMergeOrigin = true;
                                mergeRowSpan = Math.Min(mr.RowCount(), rowCount - r + 1);
                                mergeColSpan = Math.Min(mr.ColumnCount(), colCount - c + 1);
                            }
                        }
                    }

                    var styledCell = new StyledCellData
                    {
                        Text = text,
                        IsHeader = (r == 1),
                        IsBold = cell.Style.Font.Bold,
                        IsItalic = cell.Style.Font.Italic,
                        IsUnderline = cell.Style.Font.Underline != XLFontUnderlineValues.None,
                        FontName = cell.Style.Font.FontName ?? "Arial",
                        FontSize = cell.Style.Font.FontSize > 0 ? cell.Style.Font.FontSize : 10.0,
                        HorizontalAlignment = MapAlignment(cell.Style.Alignment.Horizontal, r == 1),
                        VerticalAlignment = MapVerticalAlignment(cell.Style.Alignment.Vertical),
                        WrapText = cell.Style.Alignment.WrapText,
                        TopBorderStyle = MapBorderStyle(cell.Style.Border.TopBorder),
                        BottomBorderStyle = MapBorderStyle(cell.Style.Border.BottomBorder),
                        LeftBorderStyle = MapBorderStyle(cell.Style.Border.LeftBorder),
                        RightBorderStyle = MapBorderStyle(cell.Style.Border.RightBorder),
                        ColumnWidthFeet = colWidthsFeet[c - 1],
                        RowHeightFeet = rowHeightFeet,
                        HasBackgroundColor = hasBg,
                        BgR = bgR,
                        BgG = bgG,
                        BgB = bgB,
                        HasFontColor = hasFg,
                        FgR = fgR,
                        FgG = fgG,
                        FgB = fgB,
                        IsMerged = isMerged,
                        IsMergeOrigin = isMergeOrigin,
                        MergeRowSpan = mergeRowSpan,
                        MergeColSpan = mergeColSpan
                    };
                    styledRowData.Add(styledCell);
                }

                rows.Add(rowData);
                styledRows.Add(styledRowData);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error reading cell matrix: {ex.Message}");
        }

        return (rows, styledRows);
    }

    private static string ExtractCellText(IXLCell cell, AdvancedMappingSettings? settings)
    {
        if (settings != null && settings.UseAdvancedMapping)
        {
            string rawStr = cell.GetString()?.Trim() ?? string.Empty;
            if (cell.IsEmpty() || string.IsNullOrEmpty(rawStr))
            {
                return settings.EmptyCellHandling switch
                {
                    "Display Hyphen (-)" => "-",
                    "Display 'N/A'" => "N/A",
                    "Display Zero (0)" => "0",
                    _ => string.Empty
                };
            }

            if (settings.NumericFormatHandling == "Raw Unformatted Values")
            {
                try { return cell.Value.ToString() ?? string.Empty; } catch { return rawStr; }
            }

            if (settings.PreserveNumberFormatting)
            {
                try
                {
                    string fmt = cell.GetFormattedString();
                    if (!string.IsNullOrWhiteSpace(fmt)) return fmt;
                }
                catch { }
            }

            return rawStr;
        }

        return cell.GetString() ?? string.Empty;
    }

    private static string MapBorderStyle(XLBorderStyleValues style) => style switch
    {
        XLBorderStyleValues.None => "None",
        XLBorderStyleValues.Thin or XLBorderStyleValues.Hair => "Thin / Solid",
        XLBorderStyleValues.Medium or XLBorderStyleValues.MediumDashed => "Medium",
        XLBorderStyleValues.Thick => "Thick",
        XLBorderStyleValues.Dashed => "Dashed",
        XLBorderStyleValues.Dotted => "Dotted",
        XLBorderStyleValues.DashDot or XLBorderStyleValues.MediumDashDot or XLBorderStyleValues.DashDotDot or XLBorderStyleValues.MediumDashDotDot or XLBorderStyleValues.SlantDashDot => "Dash-Dot",
        XLBorderStyleValues.Double => "Double",
        _ => "Thin / Solid"
    };

    private static string MapAlignment(XLAlignmentHorizontalValues align, bool isFirstRow = false) => align switch
    {
        XLAlignmentHorizontalValues.Center or XLAlignmentHorizontalValues.CenterContinuous => "Center",
        XLAlignmentHorizontalValues.Right => "Right",
        XLAlignmentHorizontalValues.Left => "Left",
        _ => isFirstRow ? "Center" : "Left"
    };

    private static string MapVerticalAlignment(XLAlignmentVerticalValues align) => align switch
    {
        XLAlignmentVerticalValues.Top => "Top",
        XLAlignmentVerticalValues.Bottom => "Bottom",
        _ => "Middle"
    };

    private static (bool HasColor, byte R, byte G, byte B) ExtractFillColor(IXLCell cell, XLWorkbook workbook)
    {
        try
        {
            var fill = cell.Style.Fill;
            if (fill.PatternType == XLFillPatternValues.None)
                return (false, 255, 255, 255);

            var xlColor = fill.BackgroundColor;
            var (ok, r, g, b) = ResolveXLColor(xlColor, workbook);
            if (!ok) return (false, 255, 255, 255);

            // Treat pure white as no custom fill
            if (r >= 253 && g >= 253 && b >= 253)
                return (false, 255, 255, 255);

            return (true, r, g, b);
        }
        catch
        {
            return (false, 255, 255, 255);
        }
    }

    private static (bool HasColor, byte R, byte G, byte B) ExtractFontColor(IXLCell cell, XLWorkbook workbook)
    {
        try
        {
            var xlColor = cell.Style.Font.FontColor;
            var (ok, r, g, b) = ResolveXLColor(xlColor, workbook);
            if (!ok) return (false, 0, 0, 0);

            // Treat default black as no custom font color override
            if (r <= 5 && g <= 5 && b <= 5)
                return (false, 0, 0, 0);

            return (true, r, g, b);
        }
        catch
        {
            return (false, 0, 0, 0);
        }
    }

    private static (bool Ok, byte R, byte G, byte B) ResolveXLColor(XLColor xlColor, XLWorkbook workbook)
    {
        if (xlColor == null || !xlColor.HasValue)
            return (false, 255, 255, 255);

        try
        {
            if (xlColor.ColorType == XLColorType.Color)
            {
                var c = xlColor.Color;
                return (true, c.R, c.G, c.B);
            }
            if (xlColor.ColorType == XLColorType.Indexed)
            {
                if (xlColor.Indexed == 64 || xlColor.Indexed == 65)
                    return (false, 255, 255, 255);
                var c = xlColor.Color;
                return (true, c.R, c.G, c.B);
            }
            if (xlColor.ColorType == XLColorType.Theme)
            {
                var baseColor = workbook.Theme.ResolveThemeColor(xlColor.ThemeColor).Color;
                double tint = xlColor.ThemeTint;
                byte r = ApplyTint(baseColor.R, tint);
                byte g = ApplyTint(baseColor.G, tint);
                byte b = ApplyTint(baseColor.B, tint);
                return (true, r, g, b);
            }
        }
        catch { }

        return (false, 255, 255, 255);
    }

    private static byte ApplyTint(byte channel, double tint)
    {
        double val = channel;
        if (tint < 0)
            val = val * (1.0 + tint);
        else if (tint > 0)
            val = val * (1.0 - tint) + 255.0 * tint;
        return (byte)Math.Max(0, Math.Min(255, Math.Round(val)));
    }

    private static XLWorkbook OpenWorkbookSafely(string filePath)
    {
        var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new XLWorkbook(stream);
    }

    private static List<List<string>> ReadCsvMatrix(string filePath)
    {
        var result = new List<List<string>>();
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line) && result.Count == 0)
                continue;
            result.Add(ParseCsvLine(line));
        }

        return result;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }
            else
            {
                if (ch == '"')
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    cells.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(ch);
                }
            }
        }

        cells.Add(current.ToString());
        return cells;
    }
}
