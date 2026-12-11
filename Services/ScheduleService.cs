using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Service responsible for native Revit ViewSchedule creation, field configuration, and parameter synchronization.
/// </summary>
public sealed class ScheduleService
{
    /// <summary>
    /// Creates a native Revit ViewSchedule from configuration and optional spreadsheet matrix.
    /// </summary>
    public (bool Success, string Message, ViewSchedule? Schedule) CreateNativeSchedule(
        Document? doc,
        ScheduleConfiguration config,
        List<List<string>>? matrix = null,
        List<List<StyledCellData>>? styledMatrix = null)
    {
        if (doc == null)
            return (false, "No active Revit document available.", null);

        if (doc.IsReadOnly)
            return (false, "The active Revit document is read-only.", null);

        try
        {
            // Resolve Category
            Category? targetCategory = null;
            if (config.BuiltInCategory != BuiltInCategory.INVALID)
            {
                try { targetCategory = doc.Settings.Categories.get_Item(config.BuiltInCategory); } catch { }
            }

            if (targetCategory == null && !string.IsNullOrWhiteSpace(config.CategoryName))
            {
                // Try finding by name
                foreach (Category c in doc.Settings.Categories)
                {
                    if (string.Equals(c.Name, config.CategoryName, StringComparison.OrdinalIgnoreCase))
                    {
                        targetCategory = c;
                        break;
                    }
                }
            }

            // Fallback: If configured category is missing or invalid for scheduling, resolve a valid schedulable category
            if (targetCategory == null || !ViewSchedule.IsValidCategoryForSchedule(targetCategory.Id))
            {
                var commonBics = new[]
                {
                    BuiltInCategory.OST_Doors,
                    BuiltInCategory.OST_Windows,
                    BuiltInCategory.OST_GenericModel,
                    BuiltInCategory.OST_Rooms,
                    BuiltInCategory.OST_Walls,
                    BuiltInCategory.OST_Floors,
                    BuiltInCategory.OST_Columns
                };

                foreach (var bic in commonBics)
                {
                    try
                    {
                        var c = doc.Settings.Categories.get_Item(bic);
                        if (c != null && ViewSchedule.IsValidCategoryForSchedule(c.Id))
                        {
                            targetCategory = c;
                            config.BuiltInCategory = bic;
                            config.CategoryName = c.Name;
                            break;
                        }
                    }
                    catch { }
                }

                if (targetCategory == null)
                {
                    foreach (Category c in doc.Settings.Categories)
                    {
                        if (ViewSchedule.IsValidCategoryForSchedule(c.Id))
                        {
                            targetCategory = c;
                            config.CategoryName = c.Name;
                            break;
                        }
                    }
                }
            }

            if (targetCategory == null || !ViewSchedule.IsValidCategoryForSchedule(targetCategory.Id))
            {
                return (false, $"Category '{config.CategoryName}' cannot be scheduled in Revit.", null);
            }

            using var trans = new Transaction(doc, $"Create SmartSchedule: {config.ScheduleName}");
            trans.Start();

            // Create schedule
            var schedule = ViewSchedule.CreateSchedule(doc, targetCategory.Id);
            
            // Set unique view name
            string scheduleName = EnsureUniqueScheduleName(doc, config.ScheduleName);
            schedule.Name = scheduleName;

            ConfigureScheduleFieldsAndTable(doc, schedule, config, matrix, styledMatrix);

            doc.Regenerate();
            trans.Commit();

#if REVIT2024_OR_GREATER
            config.RevitViewId = schedule.Id.Value;
#else
            config.RevitViewId = schedule.Id.IntegerValue;
#endif
            config.RevitUniqueId = schedule.UniqueId;
            config.LastSyncTime = DateTime.Now;
            config.ViewType = "Schedule View";
            config.Status = SyncStatus.Linked;
            config.StatusMessage = $"Created schedule view '{scheduleName}' successfully.";

            return (true, $"Schedule '{scheduleName}' created successfully.", schedule);
        }
        catch (Exception ex)
        {
            return (false, $"Failed to create schedule: {ex.Message}", null);
        }
    }

    /// <summary>
    /// Updates an existing Revit ViewSchedule with the latest spreadsheet matrix and formatting.
    /// </summary>
    public (bool Success, string Message) UpdateNativeSchedule(
        Document? doc,
        ViewSchedule? schedule,
        ScheduleConfiguration config,
        List<List<string>>? matrix = null,
        List<List<StyledCellData>>? styledMatrix = null)
    {
        if (doc == null || schedule == null || !schedule.IsValidObject)
            return (false, "Invalid document or schedule view.");

        if (doc.IsReadOnly)
            return (false, "The active Revit document is read-only.");

        try
        {
            using var trans = new Transaction(doc, $"Update SmartSchedule: {schedule.Name}");
            trans.Start();

            if (!string.IsNullOrWhiteSpace(config.ScheduleName) &&
                !string.Equals(schedule.Name, config.ScheduleName, StringComparison.Ordinal))
            {
                try
                {
                    schedule.Name = EnsureUniqueScheduleName(doc, config.ScheduleName, schedule.Id);
                }
                catch { }
            }

            ConfigureScheduleFieldsAndTable(doc, schedule, config, matrix, styledMatrix);

            doc.Regenerate();
            trans.Commit();

            return (true, $"Updated schedule view '{schedule.Name}' with latest spreadsheet data.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to update schedule: {ex.Message}");
        }
    }

    private void ConfigureScheduleFieldsAndTable(
        Document doc,
        ViewSchedule schedule,
        ScheduleConfiguration config,
        List<List<string>>? matrix,
        List<List<StyledCellData>>? styledMatrix)
    {
        var schedulableFields = schedule.Definition.GetSchedulableFields();

        var fieldsToAdd = new List<string>();
        if (config.SelectedFields != null && config.SelectedFields.Count > 0)
        {
            fieldsToAdd.AddRange(config.SelectedFields);
        }
        else if (matrix != null && matrix.Count > 0)
        {
            foreach (var header in matrix[0])
            {
                if (!string.IsNullOrWhiteSpace(header))
                {
                    fieldsToAdd.Add(header.Trim());
                }
            }
        }

        // Collect existing field names on the schedule
        var existingFieldIds = schedule.Definition.GetFieldOrder();
        var existingFields = existingFieldIds.Select(id => schedule.Definition.GetField(id)).ToList();

        var addedFields = new List<ScheduleField>(existingFields);
        int matchedExcelColumns = 0;

        if (fieldsToAdd.Count > 0)
        {
            foreach (var fieldName in fieldsToAdd)
            {
                bool alreadyPresent = addedFields.Any(f =>
                    string.Equals(f.GetName(), fieldName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(f.ColumnHeading, fieldName, StringComparison.OrdinalIgnoreCase));

                if (alreadyPresent)
                {
                    matchedExcelColumns++;
                    continue;
                }

                var match = schedulableFields.FirstOrDefault(sf =>
                    string.Equals(sf.GetName(doc), fieldName, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    var field = schedule.Definition.AddField(match);
                    if (config.ColumnHeadings != null && config.ColumnHeadings.TryGetValue(fieldName, out var customHeading))
                    {
                        if (!string.IsNullOrWhiteSpace(customHeading))
                        {
                            field.ColumnHeading = customHeading;
                        }
                    }
                    addedFields.Add(field);
                    matchedExcelColumns++;
                }
            }
        }

        // Revit requires at least 1 field in a ViewSchedule. Prefer a string field (e.g. Comments or Mark)
        // so we can apply a clean filter when rendering an Excel spreadsheet table in the Schedule View.
        if (addedFields.Count == 0 && schedulableFields.Count > 0)
        {
            var stringField = schedulableFields.FirstOrDefault(sf =>
                sf.ParameterId == new ElementId(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS) ||
                sf.ParameterId == new ElementId(BuiltInParameter.ALL_MODEL_MARK) ||
                string.Equals(sf.GetName(doc), "Comments", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sf.GetName(doc), "Mark", StringComparison.OrdinalIgnoreCase)) ?? schedulableFields[0];

            var fallbackField = schedule.Definition.AddField(stringField);
            addedFields.Add(fallbackField);
        }

        // Apply sorting & grouping if requested
        if (!string.IsNullOrEmpty(config.PrimarySortField) && schedule.Definition.GetSortGroupFieldCount() == 0)
        {
            var sortField = addedFields.FirstOrDefault(f =>
                string.Equals(f.GetName(), config.PrimarySortField, StringComparison.OrdinalIgnoreCase));

            if (sortField != null)
            {
                var sortOrder = config.SortAscending ? ScheduleSortOrder.Ascending : ScheduleSortOrder.Descending;
                var sortGroup = new ScheduleSortGroupField(sortField.FieldId, sortOrder);
                schedule.Definition.AddSortGroupField(sortGroup);
            }
        }

        // Populate Excel matrix into the Schedule's Header TableSectionData so the full spreadsheet table
        // (and all updates to cells, rows, and columns) is rendered with exact Excel dimensions & styles.
        if (matrix != null && matrix.Count > 0)
        {
            // Hide body column headers and filter out model body rows so only the exact Excel table is shown
            try
            {
                schedule.Definition.ShowHeaders = false;
                EnsureEmptyBodyFilter(schedule, addedFields);
            }
            catch { }

            PopulateScheduleHeaderTable(schedule, matrix, styledMatrix, config.BlackAndWhite);
        }
    }

    private static void EnsureEmptyBodyFilter(ViewSchedule schedule, List<ScheduleField> fields)
    {
        try
        {
            schedule.Definition.ClearFilters();
            foreach (var field in fields)
            {
                try
                {
                    if (schedule.Definition.CanFilterByValue(field.FieldId))
                    {
                        var filter = new ScheduleFilter(field.FieldId, ScheduleFilterType.Equal, "__SMARTSCHEDULE_TABLE_VIEW__");
                        schedule.Definition.AddFilter(filter);
                        return;
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static void PopulateScheduleHeaderTable(
        ViewSchedule schedule,
        List<List<string>> matrix,
        List<List<StyledCellData>>? styledMatrix,
        bool blackAndWhite)
    {
        try
        {
            schedule.Definition.ShowTitle = true;
            var tableData = schedule.GetTableData();
            var header = tableData.GetSectionData(SectionType.Header);
            if (header == null) return;

            int rowCount = matrix.Count;
            int colCount = matrix.Max(r => r.Count);
            if (rowCount <= 0 || colCount <= 0) return;

            // Use exact Excel column widths in Revit paper space feet (1 ft = 304.8 mm on sheet)
            double[] colWidths = new double[colCount];
            for (int c = 0; c < colCount; c++)
            {
                double? excelWidthFt = (styledMatrix != null && styledMatrix.Count > 0 && c < styledMatrix[0].Count && styledMatrix[0][c].ColumnWidthFeet > 0)
                    ? styledMatrix[0][c].ColumnWidthFeet
                    : null;

                if (excelWidthFt.HasValue)
                {
                    colWidths[c] = excelWidthFt.Value;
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
                    colWidths[c] = Math.Min(0.65, Math.Max(0.045, maxChars * 0.0061 + 0.008));
                }
            }

            double totalWidth = colWidths.Sum();
            try { tableData.Width = totalWidth; } catch { }

            int firstRow = header.FirstRowNumber;
            int firstCol = header.FirstColumnNumber;

            // Reset to 1x1 (preserving Row 0, Col 0 which holds Revit's <Schedule Name> title header)
            while (header.NumberOfRows > 1)
            {
                try { header.RemoveRow(firstRow + header.NumberOfRows - 1); }
                catch { break; }
            }
            while (header.NumberOfColumns > 1)
            {
                try { header.RemoveColumn(firstCol + header.NumberOfColumns - 1); }
                catch { break; }
            }

            // Expand columns to colCount
            while (header.NumberOfColumns < colCount)
            {
                try { header.InsertColumn(firstCol + header.NumberOfColumns); }
                catch { break; }
            }

            // Merge Row 0 across all columns for the <Schedule Name> header bar at the top
            if (header.NumberOfColumns > 1)
            {
                try
                {
                    header.MergeCells(new TableMergedCell(firstRow, firstCol, firstRow, firstCol + header.NumberOfColumns - 1));
                }
                catch { }
            }
            try { header.SetRowHeight(firstRow, 0.032); } catch { }

            // Expand rows so we have 1 title row (Row 0) + rowCount Excel rows (Rows 1..rowCount)
            int desiredTotalRows = rowCount + 1;
            while (header.NumberOfRows < desiredTotalRows)
            {
                try { header.InsertRow(firstRow + header.NumberOfRows); }
                catch { break; }
            }

            // Set exact Excel column widths
            for (int c = 0; c < Math.Min(colCount, header.NumberOfColumns); c++)
            {
                try { header.SetColumnWidth(firstCol + c, colWidths[c]); } catch { }
            }

            // Populate Excel rows into Rows 1..rowCount with exact Excel row heights, colors, and alignments
            int actualExcelRows = Math.Min(rowCount, header.NumberOfRows - 1);
            int actualExcelCols = Math.Min(colCount, header.NumberOfColumns);

            for (int r = 0; r < actualExcelRows; r++)
            {
                int targetRow = firstRow + 1 + r;

                double rowHeightFt = (styledMatrix != null && r < styledMatrix.Count && styledMatrix[r].Count > 0 && styledMatrix[r][0].RowHeightFeet > 0)
                    ? styledMatrix[r][0].RowHeightFeet
                    : 0.018;

                try { header.SetRowHeight(targetRow, rowHeightFt); } catch { }

                for (int c = 0; c < actualExcelCols; c++)
                {
                    int targetCol = firstCol + c;
                    string cellText = c < matrix[r].Count ? (matrix[r][c] ?? string.Empty) : string.Empty;

                    try { header.SetCellText(targetRow, targetCol, cellText); } catch { }

                    try
                    {
                        StyledCellData? sc = (styledMatrix != null && r < styledMatrix.Count && c < styledMatrix[r].Count)
                            ? styledMatrix[r][c]
                            : null;

                        var cellStyle = header.GetTableCellStyle(targetRow, targetCol);
                        var overrideOpts = cellStyle.GetCellStyleOverrideOptions();

                        bool isBold = sc?.IsBold ?? false;
                        bool isItalic = sc?.IsItalic ?? false;
                        bool isUnderline = sc?.IsUnderline ?? false;

                        overrideOpts.Bold = true;
                        cellStyle.IsFontBold = isBold;

                        overrideOpts.Italics = true;
                        cellStyle.IsFontItalic = isItalic;

                        overrideOpts.Underline = true;
                        cellStyle.IsFontUnderline = isUnderline;

                        overrideOpts.HorizontalAlignment = true;
                        if (sc != null && string.Equals(sc.HorizontalAlignment, "Center", StringComparison.OrdinalIgnoreCase))
                            cellStyle.FontHorizontalAlignment = HorizontalAlignmentStyle.Center;
                        else if (sc != null && string.Equals(sc.HorizontalAlignment, "Right", StringComparison.OrdinalIgnoreCase))
                            cellStyle.FontHorizontalAlignment = HorizontalAlignmentStyle.Right;
                        else
                            cellStyle.FontHorizontalAlignment = HorizontalAlignmentStyle.Left;

                        overrideOpts.VerticalAlignment = true;
                        if (sc != null && string.Equals(sc.VerticalAlignment, "Top", StringComparison.OrdinalIgnoreCase))
                            cellStyle.FontVerticalAlignment = VerticalAlignmentStyle.Top;
                        else if (sc != null && string.Equals(sc.VerticalAlignment, "Bottom", StringComparison.OrdinalIgnoreCase))
                            cellStyle.FontVerticalAlignment = VerticalAlignmentStyle.Bottom;
                        else
                            cellStyle.FontVerticalAlignment = VerticalAlignmentStyle.Middle;

                        if (sc != null && sc.HasBackgroundColor)
                        {
                            overrideOpts.BackgroundColor = true;
                            if (blackAndWhite)
                            {
                                byte gray = (byte)Math.Min(255, Math.Max(0, (int)(0.299 * sc.BgR + 0.587 * sc.BgG + 0.114 * sc.BgB)));
                                cellStyle.BackgroundColor = new Color(gray, gray, gray);
                            }
                            else
                            {
                                cellStyle.BackgroundColor = new Color(sc.BgR, sc.BgG, sc.BgB);
                            }
                        }
                        else
                        {
                            overrideOpts.BackgroundColor = false;
                        }

                        if (sc != null && sc.HasFontColor && !blackAndWhite)
                        {
                            overrideOpts.FontColor = true;
                            cellStyle.TextColor = new Color(sc.FgR, sc.FgG, sc.FgB);
                        }
                        else
                        {
                            overrideOpts.FontColor = false;
                        }

                        cellStyle.SetCellStyleOverrideOptions(overrideOpts);
                        header.SetCellStyle(targetRow, targetCol, cellStyle);
                    }
                    catch { }
                }
            }

            // Apply Excel merged cell ranges
            if (styledMatrix != null)
            {
                for (int r = 0; r < actualExcelRows && r < styledMatrix.Count; r++)
                {
                    for (int c = 0; c < actualExcelCols && c < styledMatrix[r].Count; c++)
                    {
                        var sc = styledMatrix[r][c];
                        if (sc.IsMergeOrigin && (sc.MergeRowSpan > 1 || sc.MergeColSpan > 1))
                        {
                            int startR = firstRow + 1 + r;
                            int startC = firstCol + c;
                            int endR = Math.Min(firstRow + actualExcelRows, startR + sc.MergeRowSpan - 1);
                            int endC = Math.Min(firstCol + actualExcelCols - 1, startC + sc.MergeColSpan - 1);
                            if (endR > startR || endC > startC)
                            {
                                try
                                {
                                    header.MergeCells(new TableMergedCell(startR, startC, endR, endC));
                                }
                                catch { }
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LoggingService.LogDiagnostic("ScheduleService", $"PopulateScheduleHeaderTable warning: {ex.Message}");
        }
    }

    /// <summary>
    /// Synchronizes Revit model elements using data from an Excel preview or matrix.
    /// </summary>
    public (int UpdatedCount, int ErrorCount, string Message) SyncElementParameters(
        Document doc,
        BuiltInCategory bic,
        string keyColumn,
        List<ParameterMappingItem> mappings,
        SpreadsheetPreviewData data)
    {
        if (doc == null || !doc.IsValidObject || doc.IsReadOnly)
            return (0, 0, "Invalid or read-only Revit document.");
        if (data == null || data.DataTable == null || data.DataTable.Rows.Count == 0)
            return (0, 0, "No imported spreadsheet rows found; parameter mapping was not processed.");

        var activeMappings = mappings?.Where(m => m != null && m.IsMapped && !m.IsReadOnly &&
            !string.Equals(m.DestinationParameter, "<Unmapped>", StringComparison.OrdinalIgnoreCase) &&
            data.DataTable.Columns.Contains(m.SourceColumn)).ToList() ?? new List<ParameterMappingItem>();
        if (activeMappings.Count == 0)
            return (0, 0, "No writable parameter mappings found. Check unmapped/read-only columns.");

        var elements = new FilteredElementCollector(doc)
            .OfCategory(bic)
            .WhereElementIsNotElementType()
            .ToList();
        if (elements.Count == 0)
            return (0, 0, "No model elements found for the selected category; parameters examined: 0.");

        var dirtyCells = data.GetDirtyCells();

        int examined = 0, updated = 0, unchanged = 0, skipped = 0, failed = 0;
        var operations = new List<(Element Element, Parameter Parameter, string Value)>();

        foreach (System.Data.DataRow row in data.DataTable.Rows)
        {
            int rowIndex = data.DataTable.Rows.IndexOf(row);
            Element? element = FindMatchingElement(doc, elements, data.DataTable, row, keyColumn);
            if (element == null)
            {
                skipped += activeMappings.Count;
                continue;
            }

            foreach (var map in activeMappings)
            {
                string value = row[map.SourceColumn]?.ToString()?.Trim() ?? string.Empty;
                bool isDirty = dirtyCells.Any(d => d.RowIndex == rowIndex &&
                    string.Equals(d.ColumnName, map.SourceColumn, StringComparison.OrdinalIgnoreCase));
                if (dirtyCells.Count > 0 && !isDirty)
                    continue;

                examined++;
                Parameter? parameter = element.LookupParameter(map.DestinationParameter);
                if (parameter == null)
                {
                    skipped++;
                    continue;
                }
                if (parameter.IsReadOnly)
                {
                    skipped++;
                    continue;
                }
                if (!TryParseParameterValue(doc, parameter, value, out _))
                {
                    if (string.IsNullOrWhiteSpace(value) && parameter.StorageType == StorageType.String)
                    {
                        operations.Add((element, parameter, value));
                    }
                    else
                    {
                        failed++;
                    }
                    continue;
                }

                if (ParameterValueMatches(parameter, value))
                {
                    unchanged++;
                    continue;
                }

                operations.Add((element, parameter, value));
            }
        }

        if (operations.Count == 0)
        {
            string reason = dirtyCells.Count == 0 && examined == 0
                ? "No edits detected; all imported values were unchanged or not dirty."
                : "No valid parameter changes eligible for update.";
            return (0, failed, $"Parameters examined: {examined}; changed: 0; unchanged: {unchanged}; skipped: {skipped}; failed: {failed}; transactions: 0 started/0 committed. {reason}");
        }

        int transactionsStarted = 0;
        int transactionsCommitted = 0;
        using var trans = new Transaction(doc, "SmartSchedule: Sync spreadsheet parameter values");
        try
        {
            if (trans.Start() != TransactionStatus.Started)
                return (0, failed, "Failed to start the Revit transaction for valid parameter changes.");
            transactionsStarted = 1;

            foreach (var operation in operations)
            {
                if (!operation.Element.IsValidObject || operation.Parameter == null || operation.Parameter.IsReadOnly)
                {
                    failed++;
                    continue;
                }

                bool setResult;
                try
                {
                    setResult = SetParameterValue(doc, operation.Parameter, operation.Value);
                }
                catch (Exception)
                {
                    setResult = false;
                }

                if (setResult && ParameterValueMatches(operation.Parameter, operation.Value))
                {
                    updated++;
                }
                else
                {
                    failed++;
                }
            }

            TransactionStatus commitStatus = trans.Commit();
            if (commitStatus == TransactionStatus.Committed)
                transactionsCommitted = 1;
            else
                failed += operations.Count - updated;
        }
        catch (Exception ex)
        {
            if (trans.GetStatus() == TransactionStatus.Started)
                trans.RollBack();
            failed += operations.Count - updated;
            return (updated, failed, $"Parameter transaction failed: {ex.Message}. Parameters examined: {examined}; unchanged: {unchanged}; skipped: {skipped}; transactions: {transactionsStarted} started/0 committed.");
        }

        return (updated, failed,
            $"Parameters examined: {examined}; changed successfully: {updated}; unchanged: {unchanged}; skipped: {skipped}; failed: {failed}; transactions: {transactionsStarted} started/{transactionsCommitted} committed.");
    }

    private static Element? FindMatchingElement(
        Document doc,
        IEnumerable<Element> elements,
        System.Data.DataTable table,
        System.Data.DataRow row,
        string keyColumn)
    {
        string? keyValue = string.IsNullOrWhiteSpace(keyColumn) || !table.Columns.Contains(keyColumn)
            ? null
            : row[keyColumn]?.ToString()?.Trim();

        if (string.IsNullOrEmpty(keyValue))
        {
            foreach (string candidate in new[] { "Id", "Element Id", "ElementID", "UniqueId", "Unique Id", "Mark" })
            {
                if (table.Columns.Contains(candidate))
                {
                    keyValue = row[candidate]?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(keyValue)) { keyColumn = candidate; break; }
                }
            }
        }

        if (string.IsNullOrEmpty(keyValue)) return null;

        if (string.Equals(keyColumn, "UniqueId", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(keyColumn, "Unique Id", StringComparison.OrdinalIgnoreCase))
        {
            return elements.FirstOrDefault(e => string.Equals(e.UniqueId, keyValue, StringComparison.OrdinalIgnoreCase));
        }

        if ((string.Equals(keyColumn, "Id", StringComparison.OrdinalIgnoreCase) ||
             keyColumn.IndexOf("Element", StringComparison.OrdinalIgnoreCase) >= 0) &&
            long.TryParse(keyValue, out long elementIdValue))
        {
#if REVIT2024_OR_GREATER
            var elementId = new ElementId(elementIdValue);
#else
            if (elementIdValue > int.MaxValue) return null;
            var elementId = new ElementId((int)elementIdValue);
#endif
            return elements.FirstOrDefault(e => e.Id == elementId) ?? doc.GetElement(elementId);
        }

        return elements.FirstOrDefault(e =>
        {
            var parameter = e.LookupParameter(keyColumn) ?? e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (parameter == null) return false;
            string actual = parameter.AsValueString() ?? parameter.AsString() ?? parameter.AsInteger().ToString();
            return string.Equals(actual?.Trim(), keyValue, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static bool TryParseParameterValue(Document doc, Parameter parameter, string? value, out object? parsed)
    {
        parsed = null;
        if (parameter == null) return false;
        if (string.IsNullOrWhiteSpace(value)) return parameter.StorageType == StorageType.String;

        switch (parameter.StorageType)
        {
            case StorageType.String:
                parsed = value;
                return true;
            case StorageType.Integer:
                if (int.TryParse(value, out int integer)) { parsed = integer; return true; }
                return false;
            case StorageType.Double:
                if (double.TryParse(value, out double number)) { parsed = number; return true; }
                return !string.IsNullOrWhiteSpace(value);
            case StorageType.ElementId:
                if (long.TryParse(value, out long id)) { parsed = id; return true; }
                return false;
            default:
                return false;
        }
    }

    private static bool ParameterValueMatches(Parameter parameter, string value)
    {
        try
        {
            if (parameter.StorageType == StorageType.String)
                return string.Equals(parameter.AsString()?.Trim(), value?.Trim(), StringComparison.Ordinal);

            string current = parameter.AsValueString() ?? string.Empty;
            if (string.Equals(current.Trim(), value?.Trim(), StringComparison.OrdinalIgnoreCase)) return true;

            if (parameter.StorageType == StorageType.Integer)
                return int.TryParse(value, out int input) && parameter.AsInteger() == input;

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool SetParameterValue(Document doc, Parameter parameter, string value)
    {
        if (parameter == null || parameter.IsReadOnly) return false;

        // SetValueString performs the correct display-unit conversion for Revit parameters.
        try
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                bool parsed = parameter.SetValueString(value);
                if (parsed) return true;
            }
        }
        catch { }

        switch (parameter.StorageType)
        {
            case StorageType.String:
                try { parameter.Set(value ?? string.Empty); return true; } catch { return false; }
            case StorageType.Integer:
                try
                {
                    if (!int.TryParse(value, out int integer)) return false;
                    parameter.Set(integer); return true;
                }
                catch { return false; }
            case StorageType.Double:
                try
                {
                    if (!double.TryParse(value, out double number)) return false;
                    parameter.Set(number); return true;
                }
                catch { return false; }
            case StorageType.ElementId:
                try
                {
#if REVIT2024_OR_GREATER
                    if (!long.TryParse(value, out long idValue)) return false;
                    parameter.Set(new ElementId(idValue)); return true;
#else
                    if (!long.TryParse(value, out long idValue) || idValue > int.MaxValue) return false;
                    parameter.Set(new ElementId((int)idValue)); return true;
#endif
                }
                catch { return false; }
            default:
                return false;
        }
    }

    private string EnsureUniqueScheduleName(Document doc, string baseName, ElementId? excludeId = null)
    {
        string candidate = baseName;
        int counter = 1;

        var existingNames = new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSchedule))
            .Cast<ViewSchedule>()
            .Where(vs => excludeId == null || vs.Id != excludeId)
            .Select(vs => vs.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        while (existingNames.Contains(candidate))
        {
            candidate = $"{baseName} ({++counter})";
        }

        return candidate;
    }
}
