using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Autodesk.Revit.DB;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Service responsible for tracking managed schedules, checking out-of-date states, and persisting links.
/// </summary>
public sealed class SyncService
{
    private static readonly string AppDataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SmartSchedule",
        "Storage");

    /// <summary>
    /// Checks the timestamp of the source file and updates the item's status accordingly.
    /// </summary>
    public void CheckStatus(ManagedScheduleItem item)
    {
        if (item == null) return;

        if (string.IsNullOrWhiteSpace(item.FilePath) || !File.Exists(item.FilePath))
        {
            item.Status = SyncStatus.Failed;
            item.StatusMessage = "Source file is missing or inaccessible.";
            item.ErrorDetails = $"File not found at: {item.FilePath}";
            return;
        }

        try
        {
            var fileInfo = new FileInfo(item.FilePath);
            item.LastModified = fileInfo.LastWriteTime;

            if (item.LastSynchronized.HasValue)
            {
                if (fileInfo.LastWriteTime > item.LastSynchronized.Value.AddSeconds(1))
                {
                    item.Status = SyncStatus.OutOfDate;
                    item.StatusMessage = "Source file has been modified since last sync.";
                }
                else
                {
                    item.Status = SyncStatus.Linked;
                    item.StatusMessage = "Synchronized and up-to-date.";
                }
            }
            else
            {
                item.Status = SyncStatus.Ready;
                item.StatusMessage = "Ready to create or synchronize.";
            }
        }
        catch (Exception ex)
        {
            item.Status = SyncStatus.Warning;
            item.StatusMessage = $"Unable to inspect file: {ex.Message}";
        }
    }

    /// <summary>
    /// Saves managed schedule items to persistent storage for the given Revit document.
    /// </summary>
    public void SaveManagedItems(Document? doc, IEnumerable<ManagedScheduleItem> items)
    {
        try
        {
            Directory.CreateDirectory(AppDataFolder);
            string storagePath = GetStorageFilePath(doc);

            var list = items.Select(i => new ScheduleConfiguration
            {
                Id = i.Id,
                ScheduleName = i.ViewName,
                SourceFilePath = i.FilePath,
                WorksheetName = i.WorksheetName,
                RangeSelection = i.RangeSelection,
                PageSelection = i.PageSelection,
                ViewType = i.ViewType,
                ScheduleType = i.ScheduleType,
                Dpi = i.Dpi,
                ViewScale = i.ViewScale,
                AutoSync = i.AutoSync,
                BlackAndWhite = i.BlackAndWhite,
                IsTableGenManaged = i.IsTableGenManaged,
                UseAdvancedMapping = i.UseAdvancedMapping,
                RevitViewId = i.RevitViewId,
                RevitUniqueId = i.RevitUniqueId,
                DocumentTitle = i.DocumentTitle,
                DocumentPath = i.DocumentPath,
                LastSourceModifiedTime = i.LastModified,
                LastSyncTime = i.LastSynchronized,
                Status = i.Status,
                StatusMessage = i.StatusMessage
            }).ToList();

            string json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(storagePath, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to persist SmartSchedule items: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads managed schedule items from persistent storage for the given Revit document,
    /// restoring the actual Revit view type for existing elements.
    /// </summary>
    public List<ManagedScheduleItem> LoadManagedItems(Document? doc)
    {
        var result = new List<ManagedScheduleItem>();
        try
        {
            string storagePath = GetStorageFilePath(doc);
            if (!File.Exists(storagePath))
                return result;

            string json = File.ReadAllText(storagePath);
            var configs = JsonSerializer.Deserialize<List<ScheduleConfiguration>>(json);

            if (configs != null)
            {
                foreach (var c in configs)
                {
                    var item = new ManagedScheduleItem
                    {
                        Id = c.Id,
                        ViewName = c.ScheduleName,
                        FilePath = c.SourceFilePath,
                        FileName = Path.GetFileName(c.SourceFilePath),
                        WorksheetName = c.WorksheetName,
                        RangeSelection = c.RangeSelection,
                        PageSelection = c.PageSelection,
                        ViewType = c.ViewType,
                        ScheduleType = c.ScheduleType,
                        Dpi = c.Dpi,
                        ViewScale = c.ViewScale,
                        AutoSync = c.AutoSync,
                        BlackAndWhite = c.BlackAndWhite,
                        IsTableGenManaged = c.IsTableGenManaged,
                        UseAdvancedMapping = c.UseAdvancedMapping,
                        RevitViewId = c.RevitViewId,
                        RevitUniqueId = c.RevitUniqueId,
                        DocumentTitle = c.DocumentTitle,
                        DocumentPath = c.DocumentPath,
                        LastModified = c.LastSourceModifiedTime ?? DateTime.MinValue,
                        LastSynchronized = c.LastSyncTime,
                        Status = c.Status,
                        StatusMessage = c.StatusMessage
                    };

                    // Inspect active Revit document to reflect the genuine Revit view type
                    if (doc != null && doc.IsValidObject && item.RevitViewId > 0)
                    {
                        try
                        {
#if REVIT2024_OR_GREATER
                            var elemId = new ElementId(item.RevitViewId);
#else
                            var elemId = new ElementId((int)item.RevitViewId);
#endif
                            var elem = doc.GetElement(elemId);
                            if (elem == null && !string.IsNullOrEmpty(item.RevitUniqueId))
                            {
                                elem = doc.GetElement(item.RevitUniqueId);
                            }

                            if (elem is View v)
                            {
                                if (v is ViewSchedule)
                                    item.ViewType = "Schedule View";
                                else if (v is ViewDrafting)
                                    item.ViewType = "Drafting View";
                                else if (v.ViewType == ViewType.Legend)
                                    item.ViewType = "Legend View";
                            }
                        }
                        catch { }
                    }

                    CheckStatus(item);
                    result.Add(item);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load SmartSchedule items: {ex.Message}");
        }

        return result;
    }

    private string GetStorageFilePath(Document? doc)
    {
        string docKey;
        if (doc != null && !string.IsNullOrEmpty(doc.PathName))
        {
            docKey = Path.GetFileNameWithoutExtension(doc.PathName);
        }
        else if (doc != null)
        {
            docKey = doc.Title;
        }
        else
        {
            docKey = "DefaultWorkspace";
        }

        // Clean invalid characters
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            docKey = docKey.Replace(invalid, '_');
        }

        return Path.Combine(AppDataFolder, $"{docKey}.smartschedule.json");
    }
}
