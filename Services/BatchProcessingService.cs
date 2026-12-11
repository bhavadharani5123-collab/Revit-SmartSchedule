using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Summary report of a batch processing operation.
/// </summary>
public sealed class BatchResult
{
    public int TotalAttempted { get; set; }
    public int SucceededCount { get; set; }
    public int SkippedCount { get; set; }
    public int FailedCount { get; set; }
    public ElementId? LastAppliedViewId { get; set; }
    public List<(string ItemName, bool Success, string Message)> ItemDetails { get; set; } = new();

    public string SummaryMessage
    {
        get
        {
            if (TotalAttempted == 0)
                return "No items to process.";

            if (FailedCount == 0 && SkippedCount == 0)
                return TotalAttempted == 1
                    ? "1 view applied successfully in current Revit model."
                    : $"{SucceededCount} views applied successfully in current Revit model.";

            var parts = new List<string>();
            if (SucceededCount > 0)
                parts.Add($"{SucceededCount} applied");
            if (SkippedCount > 0)
                parts.Add($"{SkippedCount} skipped");
            if (FailedCount > 0)
                parts.Add($"{FailedCount} failed");

            string msg = string.Join(", ", parts) + $" (out of {TotalAttempted} selected).";

            var firstIssue = ItemDetails.FirstOrDefault(d => !d.Success);
            if (!string.IsNullOrEmpty(firstIssue.Message))
            {
                msg += $" [{firstIssue.ItemName}: {firstIssue.Message}]";
            }

            return msg;
        }
    }
}

/// <summary>
/// Service coordinating batch update, relink, duplication, and management of schedule items.
/// </summary>
public sealed class BatchProcessingService
{
    private readonly ExcelReaderService _excelReader;
    private readonly TableGraphicsService _tableGraphics;
    private readonly ScheduleService _scheduleService;
    private readonly SyncService _syncService;

    public BatchProcessingService(
        ExcelReaderService excelReader,
        TableGraphicsService tableGraphics,
        ScheduleService scheduleService,
        SyncService syncService)
    {
        _excelReader = excelReader;
        _tableGraphics = tableGraphics;
        _scheduleService = scheduleService;
        _syncService = syncService;
    }

    /// <summary>
    /// Updates a list of managed schedule items from their source Excel files.
    /// Preserves and respects each row's actual view type (Schedule View, Drafting View, or Legend View).
    /// </summary>
    public BatchResult UpdateBatch(Document? doc, IEnumerable<ManagedScheduleItem> items)
    {
        var result = new BatchResult();
        var itemList = items.ToList();
        result.TotalAttempted = itemList.Count;

        if (itemList.Count == 0)
            return result;

        var globalSettings = AdvancedMappingSettings.Load();

        if (doc != null && (!doc.IsValidObject || doc.IsReadOnly))
        {
            string err = doc.IsReadOnly ? "The active Revit document is read-only." : "Invalid active Revit document.";
            foreach (var item in itemList)
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = err;
            }
            result.FailedCount = itemList.Count;
            result.ItemDetails.Add(("Session", false, err));
            return result;
        }

        foreach (var item in itemList)
        {
            item.Status = SyncStatus.Processing;
            item.StatusMessage = "Processing...";

            // If item was previously created in another document, reset its stale view ID so it applies to the current document
            if (doc != null &&
                !string.IsNullOrEmpty(item.DocumentTitle) &&
                !string.Equals(item.DocumentTitle, doc.Title, StringComparison.OrdinalIgnoreCase))
            {
                item.RevitViewId = -1;
                item.RevitUniqueId = string.Empty;
            }

            // ── Source file validation ───────────────────────────────────────────────
            if (string.IsNullOrWhiteSpace(item.FilePath))
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = "Skipped: no source file path is configured for this item.";
                result.FailedCount++;
                result.ItemDetails.Add((item.ViewName, false, "No file path configured."));
                continue;
            }

            if (!File.Exists(item.FilePath))
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = $"Skipped: source file not found — {item.FilePath}";
                item.ErrorDetails = $"File not found at: {item.FilePath}";
                result.FailedCount++;
                result.ItemDetails.Add((item.ViewName, false, $"Source file not found: {item.FilePath}"));
                continue;
            }

            bool isExcel = ExcelReaderService.IsExcelFile(item.FilePath);
            bool isPdf = ExcelReaderService.IsPdfFile(item.FilePath);
            bool isImage = ExcelReaderService.IsImageFile(item.FilePath);

            if (!isExcel && !isPdf && !isImage)
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = $"Unsupported file type: {Path.GetExtension(item.FilePath)}";
                result.FailedCount++;
                result.ItemDetails.Add((item.ViewName, false, "Unsupported file format."));
                continue;
            }

            if (isPdf && string.IsNullOrWhiteSpace(item.WorksheetName))
                item.WorksheetName = "PDF Document";
            else if (isImage && string.IsNullOrWhiteSpace(item.WorksheetName))
                item.WorksheetName = "Image";

            if (isExcel && string.IsNullOrWhiteSpace(item.WorksheetName))
            {
                var inspected = _excelReader.InspectFile(item.FilePath);
                if (inspected.Worksheets.Count > 0)
                    item.WorksheetName = inspected.Worksheets[0].SheetName;
            }

            if (isExcel && string.IsNullOrWhiteSpace(item.WorksheetName))
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = "Skipped: no worksheet name is configured for this item.";
                result.FailedCount++;
                result.ItemDetails.Add((item.ViewName, false, "No worksheet name configured."));
                continue;
            }

            try
            {
                bool itemUseAdvanced = item.UseAdvancedMapping ?? (item.IsTableGenManaged ? false : globalSettings.UseAdvancedMapping);
                var effectiveSettings = globalSettings.Clone();
                effectiveSettings.UseAdvancedMapping = itemUseAdvanced;

                List<List<string>> matrix = new();
                List<List<StyledCellData>> styledMatrix = new();

                if (isExcel)
                {
                    (matrix, styledMatrix) = _excelReader.ReadStyledCellMatrix(
                        item.FilePath, item.WorksheetName, item.RangeSelection, effectiveSettings);

                    if (matrix.Count == 0)
                    {
                        item.Status = SyncStatus.Failed;
                        item.StatusMessage = $"Skipped: worksheet '{item.WorksheetName}' (region: {item.RangeSelection}) contained no readable data.";
                        result.FailedCount++;
                        result.ItemDetails.Add((item.ViewName, false,
                            $"No data in worksheet '{item.WorksheetName}', region '{item.RangeSelection}'."));
                        continue;
                    }
                }

                if (doc != null)
                {
                    // ── Resolve existing Revit element (by ID, UniqueId, or matching ViewName) ──
                    Element? revitElem = ResolveExistingView(doc, item);

                    bool renderAsImage = isPdf || isImage ||
                        string.Equals(item.ScheduleType, "Image", StringComparison.OrdinalIgnoreCase);

                    if (renderAsImage)
                    {
                        string pageOrRange = isPdf
                            ? (!string.IsNullOrWhiteSpace(item.RangeSelection) && item.RangeSelection != "<Used Range>"
                                ? item.RangeSelection
                                : item.PageSelection)
                            : item.RangeSelection;

                        var (imgSuccess, imgMsg, imgView) = _tableGraphics.CreateOrUpdateImageView(
                            doc,
                            item.ViewName,
                            item.ViewType,
                            item.FilePath,
                            pageOrRange,
                            item.Dpi > 0 ? item.Dpi : 300,
                            item.BlackAndWhite,
                            item.ViewScale > 0 ? item.ViewScale : 1.0,
                            revitElem?.Id,
                            matrix,
                            styledMatrix);

                        if (imgSuccess && imgView != null)
                        {
#if REVIT2024_OR_GREATER
                            item.RevitViewId = imgView.Id.Value;
#else
                            item.RevitViewId = imgView.Id.IntegerValue;
#endif
                            item.RevitUniqueId = imgView.UniqueId;
                            item.ViewName = imgView.Name;
                            item.ScheduleType = "Image";
                            item.SourceType = ExcelReaderService.GetSourceType(item.FilePath);
                            item.ViewType = imgView is ViewSchedule
                                ? "Schedule View"
                                : (imgView.ViewType == ViewType.Legend ? "Legend View" : "Drafting View");
                            item.DocumentTitle = doc.Title;
                            item.DocumentPath = doc.PathName;
                            item.Status = SyncStatus.Updated;
                            item.StatusMessage = imgMsg;
                            item.LastSynchronized = DateTime.Now;
                            item.LastModified = File.GetLastWriteTime(item.FilePath);
                            result.SucceededCount++;
                            result.LastAppliedViewId = imgView.Id;
                            result.ItemDetails.Add((item.ViewName, true, imgMsg));
                        }
                        else
                        {
                            item.Status = SyncStatus.Failed;
                            item.StatusMessage = imgMsg;
                            result.FailedCount++;
                            result.ItemDetails.Add((item.ViewName, false, imgMsg));
                        }

                        continue;
                    }

                    // ── 1. Update existing Drafting View ─────────────────────────────
                    if (revitElem is ViewDrafting draftingView)
                    {
                        var updateRes = _tableGraphics.UpdateTableGraphicsView(
                            doc,
                            draftingView.Id,
                            matrix,
                            effectiveSettings,
                            styledMatrix,
                            item.BlackAndWhite,
                            item.ViewScale > 0 ? item.ViewScale : 1.0);

                        if (updateRes.Success)
                        {
                            item.ViewType = "Drafting View";
                            item.Status = SyncStatus.Updated;
                            item.StatusMessage = $"Updated Drafting View '{draftingView.Name}' with latest spreadsheet data.";
                            item.LastSynchronized = DateTime.Now;
                            item.LastModified = File.GetLastWriteTime(item.FilePath);
                            item.DocumentTitle = doc.Title;
                            item.DocumentPath = doc.PathName;
                            result.SucceededCount++;
                            result.LastAppliedViewId = draftingView.Id;
                            result.ItemDetails.Add((item.ViewName, true, "Drafting View updated."));
                        }
                        else
                        {
                            item.Status = SyncStatus.Failed;
                            item.StatusMessage = $"Drafting View update failed: {updateRes.Message}";
                            result.FailedCount++;
                            result.ItemDetails.Add((item.ViewName, false, updateRes.Message));
                        }
                    }
                    // ── 2. Update existing Legend View ───────────────────────────────
                    else if (revitElem is View legendView && legendView.ViewType == ViewType.Legend)
                    {
                        var updateRes = _tableGraphics.UpdateTableGraphicsView(
                            doc,
                            legendView.Id,
                            matrix,
                            effectiveSettings,
                            styledMatrix,
                            item.BlackAndWhite,
                            item.ViewScale > 0 ? item.ViewScale : 1.0);

                        if (updateRes.Success)
                        {
                            item.ViewType = "Legend View";
                            item.Status = SyncStatus.Updated;
                            item.StatusMessage = $"Updated Legend View '{legendView.Name}' with latest spreadsheet data.";
                            item.LastSynchronized = DateTime.Now;
                            item.LastModified = File.GetLastWriteTime(item.FilePath);
                            item.DocumentTitle = doc.Title;
                            item.DocumentPath = doc.PathName;
                            result.SucceededCount++;
                            result.LastAppliedViewId = legendView.Id;
                            result.ItemDetails.Add((item.ViewName, true, "Legend View updated."));
                        }
                        else
                        {
                            item.Status = SyncStatus.Failed;
                            item.StatusMessage = $"Legend View update failed: {updateRes.Message}";
                            result.FailedCount++;
                            result.ItemDetails.Add((item.ViewName, false, updateRes.Message));
                        }
                    }
                    // ── 3. Update existing Schedule View ─────────────────────────────
                    else if (revitElem is ViewSchedule existingSchedule)
                    {
                        var config = new ScheduleConfiguration
                        {
                            ScheduleName = item.ViewName,
                            SourceFilePath = item.FilePath,
                            WorksheetName = item.WorksheetName,
                            RangeSelection = item.RangeSelection,
                            ViewType = "Schedule View",
                            BlackAndWhite = item.BlackAndWhite,
                            ViewScale = item.ViewScale > 0 ? item.ViewScale : 1.0
                        };

                        var (uSuccess, uMsg) = _scheduleService.UpdateNativeSchedule(doc, existingSchedule, config, matrix, styledMatrix);
                        if (uSuccess)
                        {
                            item.ViewType = "Schedule View";
                            item.ViewName = existingSchedule.Name;
                            item.Status = SyncStatus.Updated;
                            item.StatusMessage = uMsg;
                            item.LastSynchronized = DateTime.Now;
                            item.LastModified = File.GetLastWriteTime(item.FilePath);
                            item.DocumentTitle = doc.Title;
                            item.DocumentPath = doc.PathName;
                            result.SucceededCount++;
                            result.LastAppliedViewId = existingSchedule.Id;
                            result.ItemDetails.Add((item.ViewName, true, "Schedule View updated."));
                        }
                        else
                        {
                            item.Status = SyncStatus.Failed;
                            item.StatusMessage = uMsg;
                            result.FailedCount++;
                            result.ItemDetails.Add((item.ViewName, false, uMsg));
                        }
                    }
                    // ── 4. No existing Revit element → CREATE NEW matching ViewType ──
                    else
                    {
                        if (string.Equals(item.ViewType, "Schedule View", StringComparison.OrdinalIgnoreCase))
                        {
                            var config = new ScheduleConfiguration
                            {
                                ScheduleName = item.ViewName,
                                SourceFilePath = item.FilePath,
                                WorksheetName = item.WorksheetName,
                                RangeSelection = item.RangeSelection,
                                ViewType = "Schedule View",
                                BlackAndWhite = item.BlackAndWhite,
                                ViewScale = item.ViewScale > 0 ? item.ViewScale : 1.0
                            };

                            var (sSuccess, sMsg, newSched) = _scheduleService.CreateNativeSchedule(doc, config, matrix, styledMatrix);
                            if (sSuccess && newSched != null)
                            {
#if REVIT2024_OR_GREATER
                                item.RevitViewId = newSched.Id.Value;
#else
                                item.RevitViewId = newSched.Id.IntegerValue;
#endif
                                item.RevitUniqueId = newSched.UniqueId;
                                item.ViewName = newSched.Name;
                                item.ViewType = "Schedule View";
                                item.DocumentTitle = doc.Title;
                                item.DocumentPath = doc.PathName;
                                item.Status = SyncStatus.Updated;
                                item.StatusMessage = $"Applied Schedule View '{newSched.Name}' in current Revit project.";
                                item.LastSynchronized = DateTime.Now;
                                item.LastModified = File.GetLastWriteTime(item.FilePath);
                                result.SucceededCount++;
                                result.LastAppliedViewId = newSched.Id;
                                result.ItemDetails.Add((item.ViewName, true, "Schedule View created."));
                            }
                            else
                            {
                                item.Status = SyncStatus.Failed;
                                item.StatusMessage = $"Schedule creation failed: {sMsg}";
                                result.FailedCount++;
                                result.ItemDetails.Add((item.ViewName, false, sMsg));
                            }
                        }
                        else if (string.Equals(item.ViewType, "Legend View", StringComparison.OrdinalIgnoreCase))
                        {
                            var (lSuccess, lMsg, newLegend) = _tableGraphics.CreateTableLegendView(
                                doc,
                                item.ViewName,
                                matrix,
                                blackAndWhite: item.BlackAndWhite,
                                scale: item.ViewScale > 0 ? item.ViewScale : 1.0,
                                settings: effectiveSettings,
                                styledMatrix: styledMatrix);

                            if (lSuccess && newLegend != null)
                            {
#if REVIT2024_OR_GREATER
                                item.RevitViewId = newLegend.Id.Value;
#else
                                item.RevitViewId = newLegend.Id.IntegerValue;
#endif
                                item.RevitUniqueId = newLegend.UniqueId;
                                item.ViewName = newLegend.Name;
                                item.ViewType = "Legend View";
                                item.DocumentTitle = doc.Title;
                                item.DocumentPath = doc.PathName;
                                item.Status = SyncStatus.Updated;
                                item.StatusMessage = $"Applied Legend View '{newLegend.Name}' in current Revit project.";
                                item.LastSynchronized = DateTime.Now;
                                item.LastModified = File.GetLastWriteTime(item.FilePath);
                                result.SucceededCount++;
                                result.LastAppliedViewId = newLegend.Id;
                                result.ItemDetails.Add((item.ViewName, true, "Legend View created."));
                            }
                            else
                            {
                                item.Status = SyncStatus.Failed;
                                item.StatusMessage = $"Legend creation failed: {lMsg}";
                                result.FailedCount++;
                                result.ItemDetails.Add((item.ViewName, false, lMsg));
                            }
                        }
                        else // Drafting View (default)
                        {
                            var (dSuccess, dMsg, newDraft) = _tableGraphics.CreateTableDraftingView(
                                doc,
                                item.ViewName,
                                matrix,
                                blackAndWhite: item.BlackAndWhite,
                                scale: item.ViewScale > 0 ? item.ViewScale : 1.0,
                                settings: effectiveSettings,
                                styledMatrix: styledMatrix);

                            if (dSuccess && newDraft != null)
                            {
#if REVIT2024_OR_GREATER
                                item.RevitViewId = newDraft.Id.Value;
#else
                                item.RevitViewId = newDraft.Id.IntegerValue;
#endif
                                item.RevitUniqueId = newDraft.UniqueId;
                                item.ViewName = newDraft.Name;
                                item.ViewType = "Drafting View";
                                item.DocumentTitle = doc.Title;
                                item.DocumentPath = doc.PathName;
                                item.Status = SyncStatus.Updated;
                                item.StatusMessage = $"Applied Drafting View '{newDraft.Name}' in current Revit project.";
                                item.LastSynchronized = DateTime.Now;
                                item.LastModified = File.GetLastWriteTime(item.FilePath);
                                result.SucceededCount++;
                                result.LastAppliedViewId = newDraft.Id;
                                result.ItemDetails.Add((item.ViewName, true, "Drafting View created."));
                            }
                            else
                            {
                                item.Status = SyncStatus.Failed;
                                item.StatusMessage = $"Drafting view creation failed: {dMsg}";
                                result.FailedCount++;
                                result.ItemDetails.Add((item.ViewName, false, dMsg));
                            }
                        }
                    }
                }
                else
                {
                    // ── Standalone / design-time mode (no Revit document) ────────────
                    item.Status = SyncStatus.Updated;
                    item.StatusMessage = $"Source verified (standalone mode — {item.ViewType}).";
                    item.LastSynchronized = DateTime.Now;
                    result.SucceededCount++;
                    result.ItemDetails.Add((item.ViewName, true, $"Verified {item.ViewType} in standalone mode."));
                }
            }
            catch (Exception ex)
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = $"Error: {ex.Message}";
                item.ErrorDetails = ex.ToString();
                result.FailedCount++;
                result.ItemDetails.Add((item.ViewName, false, ex.Message));
            }
        }

        return result;
    }

    private static Element? ResolveExistingView(Document doc, ManagedScheduleItem item)
    {
        Element? revitElem = null;

        if (item.RevitViewId > 0)
        {
#if REVIT2024_OR_GREATER
            var elemId = new ElementId(item.RevitViewId);
#else
            var elemId = new ElementId((int)item.RevitViewId);
#endif
            try { revitElem = doc.GetElement(elemId); } catch { }
        }

        if (revitElem == null && !string.IsNullOrWhiteSpace(item.RevitUniqueId))
        {
            try { revitElem = doc.GetElement(item.RevitUniqueId); } catch { }
        }

        // Verify the resolved element matches the desired ViewType
        if (revitElem != null)
        {
            bool matchesRequestedType =
                (string.Equals(item.ViewType, "Schedule View", StringComparison.OrdinalIgnoreCase) && revitElem is ViewSchedule) ||
                (string.Equals(item.ViewType, "Drafting View", StringComparison.OrdinalIgnoreCase) && revitElem is ViewDrafting) ||
                (string.Equals(item.ViewType, "Legend View", StringComparison.OrdinalIgnoreCase) && revitElem is View v && v.ViewType == ViewType.Legend);

            if (!matchesRequestedType)
            {
                revitElem = null;
                item.RevitViewId = -1;
                item.RevitUniqueId = string.Empty;
            }
        }

        // If no linked element was found by ID, check if a view of the target ViewType with the same name already exists in the model
        if (revitElem == null && !string.IsNullOrWhiteSpace(item.ViewName))
        {
            var candidateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                item.ViewName.Trim()
            };

            if (!string.IsNullOrWhiteSpace(item.WorksheetName))
            {
                candidateNames.Add($"{item.WorksheetName} Schedule");
                candidateNames.Add($"{item.WorksheetName} Drafting");
                candidateNames.Add($"{item.WorksheetName} Legend");
                candidateNames.Add(item.WorksheetName);
            }

            if (string.Equals(item.ViewType, "Schedule View", StringComparison.OrdinalIgnoreCase))
            {
                revitElem = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewSchedule))
                    .Cast<ViewSchedule>()
                    .FirstOrDefault(vs => !vs.IsTemplate && candidateNames.Contains(vs.Name));
            }
            else if (string.Equals(item.ViewType, "Legend View", StringComparison.OrdinalIgnoreCase))
            {
                revitElem = new FilteredElementCollector(doc)
                    .OfClass(typeof(View))
                    .Cast<View>()
                    .FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.Legend && candidateNames.Contains(v.Name));
            }
            else
            {
                revitElem = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewDrafting))
                    .Cast<ViewDrafting>()
                    .FirstOrDefault(vd => !vd.IsTemplate && candidateNames.Contains(vd.Name));
            }

            if (revitElem != null)
            {
#if REVIT2024_OR_GREATER
                item.RevitViewId = revitElem.Id.Value;
#else
                item.RevitViewId = revitElem.Id.IntegerValue;
#endif
                item.RevitUniqueId = revitElem.UniqueId;
            }
        }

        return revitElem;
    }

    /// <summary>
    /// Duplicates a managed configuration item, preserving its exact ViewType.
    /// </summary>
    public ManagedScheduleItem DuplicateItem(ManagedScheduleItem source)
    {
        return new ManagedScheduleItem
        {
            Id = Guid.NewGuid(),
            ViewName = $"{source.ViewName} (Copy)",
            FilePath = source.FilePath,
            FileName = source.FileName,
            WorksheetName = source.WorksheetName,
            RangeSelection = source.RangeSelection,
            ViewType = source.ViewType,
            Dpi = source.Dpi,
            ViewScale = source.ViewScale,
            AutoSync = source.AutoSync,
            BlackAndWhite = source.BlackAndWhite,
            LastModified = source.LastModified,
            LastSynchronized = null,
            Status = SyncStatus.Ready,
            StatusMessage = $"Duplicated {source.ViewType} configuration; ready to apply.",
            RevitViewId = -1,
            RevitUniqueId = string.Empty
        };
    }

    /// <summary>
    /// Opens the source Excel file in default system spreadsheet application.
    /// </summary>
    public bool OpenSourceFile(ManagedScheduleItem item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.FilePath) || !File.Exists(item.FilePath))
            return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = item.FilePath,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Opens the containing folder of the source file in Windows File Explorer.
    /// </summary>
    public bool OpenSourceFolder(ManagedScheduleItem item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.FilePath))
            return false;

        try
        {
            string? dir = Path.GetDirectoryName(item.FilePath);
            if (Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
                return true;
            }
        }
        catch { }

        return false;
    }
}
