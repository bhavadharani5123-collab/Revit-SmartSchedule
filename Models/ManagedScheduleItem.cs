using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SmartSchedule.Models;

/// <summary>
/// Row item for the Manage & Sync master grid.
/// </summary>
public sealed partial class ManagedScheduleItem : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private Guid _id = Guid.NewGuid();

    [ObservableProperty]
    private SyncStatus _status = SyncStatus.Ready;

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private string _sourceType = "Excel";

    [ObservableProperty]
    private string _scheduleType = "Table";

    [ObservableProperty]
    private string _viewName = "Schedule";

    [ObservableProperty]
    private int _dpi = 300;

    [ObservableProperty]
    private bool _autoSync;

    [ObservableProperty]
    private bool _blackAndWhite;

    [ObservableProperty]
    private DateTime _lastModified = DateTime.Now;

    [ObservableProperty]
    private DateTime? _lastSynchronized;

    [ObservableProperty]
    private string _worksheetName = string.Empty;

    [ObservableProperty]
    private string _rangeSelection = "<Used Range>";

    /// <summary>Page selection for Word/PDF sources (e.g. "All Pages", "1", "1-3").</summary>
    [ObservableProperty]
    private string _pageSelection = "All Pages";

    [ObservableProperty]
    private string _viewType = "Schedule View";

    /// <summary>Indicates whether this item originated from legacy TableGen metadata.</summary>
    [ObservableProperty]
    private bool _isTableGenManaged;

    /// <summary>Per-item override for Advanced Mapping. When null, inherits global setting.</summary>
    [ObservableProperty]
    private bool? _useAdvancedMapping;

    [ObservableProperty]
    private double _viewScale = 1.0;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string _fileName = string.Empty;

    [ObservableProperty]
    private long _revitViewId = -1;

    [ObservableProperty]
    private string _revitUniqueId = string.Empty;

    [ObservableProperty]
    private string _documentTitle = string.Empty;

    [ObservableProperty]
    private string _documentPath = string.Empty;

    [ObservableProperty]
    private string _errorDetails = string.Empty;

    public string StatusBadgeText => Status switch
    {
        SyncStatus.Ready => "Ready",
        SyncStatus.Linked => "Linked",
        SyncStatus.OutOfDate => "Out of Date",
        SyncStatus.Processing => "Processing",
        SyncStatus.Updated => "Updated",
        SyncStatus.Warning => "Warning",
        SyncStatus.Failed => "Failed",
        SyncStatus.Unlinked => "Unlinked",
        _ => "Unknown"
    };

    public string StatusBadgeColor => Status switch
    {
        SyncStatus.Ready => "#0284C7",      // Blue
        SyncStatus.Linked => "#10B981",     // Green
        SyncStatus.OutOfDate => "#F59E0B",  // Amber
        SyncStatus.Processing => "#6366F1", // Indigo
        SyncStatus.Updated => "#10B981",    // Green
        SyncStatus.Warning => "#F97316",    // Orange
        SyncStatus.Failed => "#EF4444",     // Red
        SyncStatus.Unlinked => "#64748B",   // Slate
        _ => "#94A3B8"
    };
}
