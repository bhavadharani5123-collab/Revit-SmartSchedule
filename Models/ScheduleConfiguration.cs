using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace SmartSchedule.Models;

/// <summary>
/// Output view presentation mode.
/// </summary>
public enum SchedulePresentationMode
{
    NativeSchedule,
    GraphicalDraftingView,
    MultiSheetLegendView
}

/// <summary>
/// Status of a managed schedule item.
/// </summary>
public enum SyncStatus
{
    Ready,
    Linked,
    OutOfDate,
    Processing,
    Updated,
    Warning,
    Failed,
    Unlinked
}

/// <summary>
/// Configuration for creating, updating, and syncing a schedule or table view.
/// </summary>
public sealed class ScheduleConfiguration
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ScheduleName { get; set; } = "New Schedule";
    public string CategoryName { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public BuiltInCategory BuiltInCategory { get; set; } = BuiltInCategory.INVALID;
    public SchedulePresentationMode PresentationMode { get; set; } = SchedulePresentationMode.NativeSchedule;

    // Source link info
    public string SourceFilePath { get; set; } = string.Empty;
    public string WorksheetName { get; set; } = string.Empty;
    public string RangeSelection { get; set; } = "<Used Range>";
    public string CustomRangeAddress { get; set; } = string.Empty;
    /// <summary>Page selection string for Word/PDF sources (e.g. "All Pages", "1", "1-3").</summary>
    public string PageSelection { get; set; } = "All Pages";

    // View settings
    public string ViewType { get; set; } = "Schedule View";
    /// <summary>Import type: "Table" or "Image". Only Excel supports Table mode.</summary>
    public string ScheduleType { get; set; } = "Table";
    public int Dpi { get; set; } = 300;
    public double ViewScale { get; set; } = 1.0;
    public bool AutoSync { get; set; } = false;
    public bool BlackAndWhite { get; set; } = false;
    public bool IsTableGenManaged { get; set; } = false;
    public bool? UseAdvancedMapping { get; set; } = null;

    // Parameters and Fields
    public List<string> SelectedFields { get; set; } = new();
    public Dictionary<string, string> ColumnHeadings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, double> ColumnWidths { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string PrimarySortField { get; set; } = string.Empty;
    public bool SortAscending { get; set; } = true;
    public string GroupByField { get; set; } = string.Empty;
    public bool IncludeTotals { get; set; } = true;

    // Tracking
    public long RevitViewId { get; set; } = -1;
    public string RevitUniqueId { get; set; } = string.Empty;
    public string DocumentTitle { get; set; } = string.Empty;
    public string DocumentPath { get; set; } = string.Empty;
    public DateTime? LastSourceModifiedTime { get; set; }
    public DateTime? LastSyncTime { get; set; }
    public SyncStatus Status { get; set; } = SyncStatus.Ready;
    public string StatusMessage { get; set; } = "Ready to configure";
}
