using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Data;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartSchedule.Models;
using SmartSchedule.Services;

namespace SmartSchedule.ViewModels;

/// <summary>
/// Master ViewModel orchestrating the SmartSchedule workflow, views, and Revit integration.
/// </summary>
public sealed partial class SmartScheduleViewModel : ObservableObject
{
    private readonly Document? _doc;
    private readonly ExcelReaderService _excelReader;
    private readonly CategoryService _categoryService;
    private readonly ParameterService _parameterService;
    private readonly ScheduleService _scheduleService;
    private readonly TableGraphicsService _tableGraphics;
    private readonly SyncService _syncService;
    private readonly BatchProcessingService _batchService;
    private readonly LoggingService _logging;
    private readonly ParameterUpdateEventHandler? _parameterUpdateHandler;
    private readonly ExternalEvent? _parameterUpdateExternalEvent;

    #region Navigation & Context

    [ObservableProperty]
    private int _selectedTabIndex = 0;

    [ObservableProperty]
    private string _documentName = "No Document Open";

    [ObservableProperty]
    private string _revitVersionText = "Revit 2026";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _currentOperationStatus = "Ready";

    [ObservableProperty]
    private double _progressPercentage = 0;

    #endregion

    #region Overview Dashboard

    [ObservableProperty]
    private int _totalLinkedSourcesCount;

    [ObservableProperty]
    private int _totalSchedulesCount;

    [ObservableProperty]
    private int _outOfDateCount;

    [ObservableProperty]
    private int _recentErrorsCount;

    public ObservableCollection<ActivityLogEntry> ActivityLog => _logging.ActivityLog;

    #endregion

    #region Screen 2: Import Sources

    public ObservableCollection<ExcelSourceFile> ImportedFiles { get; } = new();

    [ObservableProperty]
    private ExcelSourceFile? _selectedImportFile;

    #endregion

    #region Screen 3: Worksheets & Ranges

    public ObservableCollection<ExcelWorksheetInfo> AvailableWorksheets { get; } = new();

    [ObservableProperty]
    private ExcelWorksheetInfo? _selectedWorksheet;

    public ObservableCollection<string> AvailableRanges { get; } = new();

    [ObservableProperty]
    private string _selectedRange = "<Used Range>";

    [ObservableProperty]
    private SpreadsheetPreviewData _previewData = new();

    [ObservableProperty]
    private DataView? _previewDataView;

    [ObservableProperty]
    private string _scheduleTargetName = "Smart Schedule";

    [ObservableProperty]
    private string _selectedTargetViewType = "Schedule View";

    public List<string> TargetViewTypes { get; } = new()
    {
        "Schedule View",
        "Drafting View",
        "Legend View"
    };

    #endregion

    #region Screen 4: Configure Schedules

    public ObservableCollection<SchedulableCategoryItem> SchedulableCategories { get; } = new();

    [ObservableProperty]
    private SchedulableCategoryItem? _selectedCategory;

    [ObservableProperty]
    private string _categorySearchText = string.Empty;

    public ObservableCollection<ParameterInfo> AvailableParameters { get; } = new();

    public ObservableCollection<ParameterInfo> SelectedParameters { get; } = new();

    [ObservableProperty]
    private ParameterInfo? _selectedAvailableParam;

    [ObservableProperty]
    private ParameterInfo? _selectedSelectedParam;

    [ObservableProperty]
    private SchedulePresentationMode _presentationMode = SchedulePresentationMode.NativeSchedule;

    [ObservableProperty]
    private string _primarySortField = "Mark";

    [ObservableProperty]
    private bool _sortAscending = true;

    [ObservableProperty]
    private string _groupByField = string.Empty;

    [ObservableProperty]
    private bool _includeTotals = true;

    #endregion

    #region Screen 5: Mapping & Formatting

    public ObservableCollection<ParameterMappingItem> ParameterMappings { get; } = new();

    [ObservableProperty]
    private string _updateBehavior = "Update Data (Preserve Formatting)";

    public List<string> UpdateBehaviors { get; } = new()
    {
        "Update Data (Preserve Formatting)",
        "Recreate Presentation (Full Rebuild)"
    };

    [ObservableProperty]
    private string _numericFormat = "System Regional Settings";

    public List<string> NumericFormats { get; } = new()
    {
        "System Regional Settings",
        "Period Decimal (1,234.56)",
        "Comma Decimal (1.234,56)"
    };

    [ObservableProperty]
    private bool _blackAndWhiteFormatting = false;

    [ObservableProperty]
    private int _scheduleDpi = 300;

    [ObservableProperty]
    private double _viewScaleValue = 1.0;

    #endregion

    #region Screen 6: Manage & Sync

    public ObservableCollection<ManagedScheduleItem> ManagedItems { get; } = new();

    [ObservableProperty]
    private ManagedScheduleItem? _selectedManagedItem;

    [ObservableProperty]
    private string _manageSearchText = string.Empty;

    [ObservableProperty]
    private string _statusFilter = "All Statuses";

    public List<string> StatusFilterOptions { get; } = new()
    {
        "All Statuses",
        "Linked",
        "Out of Date",
        "Ready",
        "Warning",
        "Failed"
    };

    [ObservableProperty]
    private string _typeFilter = "All Types";

    public List<string> TypeFilterOptions { get; } = new()
    {
        "All Types",
        "Schedule View",
        "Drafting View",
        "Legend View"
    };

    public ICollectionView FilteredManagedItemsView { get; private set; }

    #endregion

    #region Screen 7: Settings

    [ObservableProperty]
    private SmartScheduleSettings _settings = new();

    #endregion

    #region Footer Metrics & TableGen Counters

    [ObservableProperty]
    private int _footerTotalCount;

    [ObservableProperty]
    private int _footerSelectedCount;

    [ObservableProperty]
    private int _footerReadyCount;

    [ObservableProperty]
    private int _footerFailedCount;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _legendsCount;

    [ObservableProperty]
    private int _schedulesCount;

    [ObservableProperty]
    private int _draftingCount;

    [ObservableProperty]
    private int _stagingCount;

    private bool _isUpdatingAllSelected;

    [ObservableProperty]
    private bool? _isAllSelected = false;

    partial void OnIsAllSelectedChanged(bool? value)
    {
        if (_isUpdatingAllSelected || value == null) return;
        _isUpdatingAllSelected = true;
        foreach (var item in ManagedItems)
        {
            item.IsSelected = value.Value;
        }
        _isUpdatingAllSelected = false;
        RecalculateMetrics();
    }

    #endregion

    public SmartScheduleViewModel() : this(null) { }

    public SmartScheduleViewModel(Document? doc)
    {
        _doc = doc;
        _excelReader = new ExcelReaderService();
        _categoryService = new CategoryService();
        _parameterService = new ParameterService();
        _scheduleService = new ScheduleService();
        _tableGraphics = new TableGraphicsService();
        _syncService = new SyncService();
        _logging = new LoggingService();
        _batchService = new BatchProcessingService(_excelReader, _tableGraphics, _scheduleService, _syncService);

        if (_doc != null)
        {
            _parameterUpdateHandler = new ParameterUpdateEventHandler();
            _parameterUpdateHandler.Completed += (_, _) =>
            {
                IsBusy = false;
                CurrentOperationStatus = _parameterUpdateHandler.ResultMessage;
                _logging.LogInfo("Parameter Update", "Revit Transaction", CurrentOperationStatus);
            };
            _parameterUpdateExternalEvent = ExternalEvent.Create(_parameterUpdateHandler);
        }

        InitializeContext();
        InitializeCategories();
        InitializeManagedItems();

        FilteredManagedItemsView = CollectionViewSource.GetDefaultView(ManagedItems);
        FilteredManagedItemsView.Filter = FilterManagedItem;

        RecalculateMetrics();
    }

    private void InitializeContext()
    {
        if (_doc != null)
        {
            DocumentName = !string.IsNullOrEmpty(_doc.PathName)
                ? Path.GetFileName(_doc.PathName)
                : _doc.Title ?? "Untitled Project";

#if REVIT2027_OR_GREATER
            RevitVersionText = "Autodesk Revit 2027";
#elif REVIT2026_OR_GREATER
            RevitVersionText = "Autodesk Revit 2026";
#elif REVIT2025_OR_GREATER
            RevitVersionText = "Autodesk Revit 2025";
#elif REVIT2024_OR_GREATER
            RevitVersionText = "Autodesk Revit 2024";
#else
            RevitVersionText = "Autodesk Revit 2023";
#endif
            _logging.LogInfo("Session", "Initialize", $"Connected to document: {DocumentName} ({RevitVersionText})");
        }
        else
        {
            DocumentName = "Sample Project (Detached)";
            RevitVersionText = "Revit Add-in Mode";
            _logging.LogInfo("Session", "Initialize", "Running in standalone design/test mode.");
        }
    }

    private void InitializeCategories()
    {
        var cats = _categoryService.GetSchedulableCategories(_doc);
        SchedulableCategories.Clear();
        foreach (var c in cats)
        {
            SchedulableCategories.Add(c);
        }

        SelectedCategory = SchedulableCategories.FirstOrDefault(c => c.BuiltInCategory == BuiltInCategory.OST_Doors)
                        ?? SchedulableCategories.FirstOrDefault();
    }

    private void InitializeManagedItems()
    {
        var loaded = _syncService.LoadManagedItems(_doc);
        ManagedItems.Clear();

        if (loaded.Count > 0)
        {
            foreach (var item in loaded)
            {
                // Discard phantom sample files that do not exist on disk
                if (item.FilePath == "Sample_Doors.xlsx" && !File.Exists(item.FilePath))
                    continue;

                AttachItemEvents(item);
                ManagedItems.Add(item);
            }
        }

        RecalculateMetrics();
    }

    private void AttachItemEvents(ManagedScheduleItem item)
    {
        item.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(ManagedScheduleItem.ScheduleType))
            {
                if (!ExcelReaderService.IsExcelFile(item.FilePath) &&
                    string.Equals(item.ScheduleType, "Table", StringComparison.OrdinalIgnoreCase))
                {
                    item.ScheduleType = "Image";
                    CurrentOperationStatus = $"PDF and Image files only support Image mode ('{item.ViewName}').";
                }
            }

            if (e.PropertyName == nameof(ManagedScheduleItem.IsSelected) ||
                e.PropertyName == nameof(ManagedScheduleItem.Status) ||
                e.PropertyName == nameof(ManagedScheduleItem.ViewType))
            {
                RecalculateMetrics();
            }
        };
    }

    public void RecalculateMetrics()
    {
        TotalLinkedSourcesCount = ManagedItems.Select(i => i.FilePath).Distinct().Count(f => !string.IsNullOrEmpty(f));
        TotalSchedulesCount = ManagedItems.Count;
        OutOfDateCount = ManagedItems.Count(i => i.Status == SyncStatus.OutOfDate);
        RecentErrorsCount = ManagedItems.Count(i => i.Status == SyncStatus.Failed || i.Status == SyncStatus.Warning);

        FooterTotalCount = ManagedItems.Count;
        FooterSelectedCount = ManagedItems.Count(i => i.IsSelected);
        FooterReadyCount = ManagedItems.Count(i => i.Status == SyncStatus.Ready || i.Status == SyncStatus.Linked);
        FooterFailedCount = ManagedItems.Count(i => i.Status == SyncStatus.Failed);

        // DiRoots TableGen metrics
        TotalCount = ManagedItems.Count;
        LegendsCount = ManagedItems.Count(i => !string.IsNullOrEmpty(i.ViewType) && i.ViewType.IndexOf("Legend", StringComparison.OrdinalIgnoreCase) >= 0);
        SchedulesCount = ManagedItems.Count(i => !string.IsNullOrEmpty(i.ViewType) && i.ViewType.IndexOf("Schedule", StringComparison.OrdinalIgnoreCase) >= 0);
        DraftingCount = ManagedItems.Count(i => !string.IsNullOrEmpty(i.ViewType) && i.ViewType.IndexOf("Drafting", StringComparison.OrdinalIgnoreCase) >= 0);
        StagingCount = ManagedItems.Count(i => i.Status == SyncStatus.Ready || i.RevitViewId <= 0);

        if (!_isUpdatingAllSelected)
        {
            _isUpdatingAllSelected = true;
            int sel = ManagedItems.Count(i => i.IsSelected);
            if (ManagedItems.Count == 0 || sel == 0)
                IsAllSelected = false;
            else if (sel == ManagedItems.Count)
                IsAllSelected = true;
            else
                IsAllSelected = null;
            _isUpdatingAllSelected = false;
        }
    }

    private bool FilterManagedItem(object obj)
    {
        if (obj is not ManagedScheduleItem item) return false;

        // Search text filter
        if (!string.IsNullOrWhiteSpace(ManageSearchText))
        {
            bool match = (item.ViewName?.IndexOf(ManageSearchText, StringComparison.OrdinalIgnoreCase) >= 0)
                      || (item.FileName?.IndexOf(ManageSearchText, StringComparison.OrdinalIgnoreCase) >= 0)
                      || (item.WorksheetName?.IndexOf(ManageSearchText, StringComparison.OrdinalIgnoreCase) >= 0)
                      || (item.FilePath?.IndexOf(ManageSearchText, StringComparison.OrdinalIgnoreCase) >= 0);

            if (!match) return false;
        }

        // Status filter
        if (StatusFilter != "All Statuses")
        {
            if (StatusFilter == "Linked" && item.Status != SyncStatus.Linked) return false;
            if (StatusFilter == "Out of Date" && item.Status != SyncStatus.OutOfDate) return false;
            if (StatusFilter == "Ready" && item.Status != SyncStatus.Ready) return false;
            if (StatusFilter == "Warning" && item.Status != SyncStatus.Warning) return false;
            if (StatusFilter == "Failed" && item.Status != SyncStatus.Failed) return false;
        }

        // Type filter
        if (TypeFilter != "All Types")
        {
            if (!string.Equals(item.ViewType, TypeFilter, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    partial void OnManageSearchTextChanged(string value) => FilteredManagedItemsView?.Refresh();
    partial void OnStatusFilterChanged(string value) => FilteredManagedItemsView?.Refresh();
    partial void OnTypeFilterChanged(string value) => FilteredManagedItemsView?.Refresh();

    partial void OnSelectedCategoryChanged(SchedulableCategoryItem? value)
    {
        if (value == null) return;
        LoadParametersForCategory(value.BuiltInCategory);
    }

    private void LoadParametersForCategory(BuiltInCategory bic)
    {
        AvailableParameters.Clear();
        SelectedParameters.Clear();

        var paramList = _parameterService.GetParametersForCategory(_doc, bic);
        foreach (var p in paramList)
        {
            AvailableParameters.Add(p);
        }

        // Select sensible default fields
        var standardDefaults = new[] { "Mark", "Type Name", "Family", "Width", "Height", "Level" };
        foreach (var defName in standardDefaults)
        {
            var match = AvailableParameters.FirstOrDefault(p => string.Equals(p.Name, defName, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                SelectedParameters.Add(match);
            }
        }

        // Remap if preview data is loaded
        if (PreviewData != null && PreviewData.ColumnNames.Count > 0)
        {
            UpdateParameterMappings();
        }
    }

    private void UpdateParameterMappings()
    {
        ParameterMappings.Clear();
        var mappings = _parameterService.AutoMapColumns(PreviewData.ColumnNames, AvailableParameters);
        foreach (var m in mappings)
        {
            ParameterMappings.Add(m);
        }
    }

    #region Navigation Commands

    [RelayCommand]
    private void NavigateToTab(object? parameter)
    {
        if (parameter is int idx)
        {
            SelectedTabIndex = idx;
        }
        else if (parameter != null && int.TryParse(parameter.ToString(), out int parsed))
        {
            SelectedTabIndex = parsed;
        }
    }

    [RelayCommand]
    private void NavigateToImport() => SelectedTabIndex = 1;

    [RelayCommand]
    private void NavigateToConfigure() => SelectedTabIndex = 3;

    [RelayCommand]
    private void NavigateToManage() => SelectedTabIndex = 5;

    [RelayCommand]
    private void NavigateToSettings() => SelectedTabIndex = 6;

    #endregion

    #region Screen 2: Import Commands

    public void AddFiles(IEnumerable<string> filePaths)
    {
        bool changedManaged = false;
        foreach (var path in filePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            if (!ExcelReaderService.IsSupportedSourceFile(path)) continue;

            var inspected = _excelReader.InspectFile(path);

            // Avoid duplicates in ImportedFiles
            var existingImport = ImportedFiles.FirstOrDefault(f => string.Equals(f.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (existingImport == null)
            {
                ImportedFiles.Add(inspected);
                _logging.LogInfo("Import", "Add File", $"Loaded {inspected.FileName}");
            }

            // Add or refresh in ManagedItems
            var existingManaged = ManagedItems.Where(m => string.Equals(m.FilePath, path, StringComparison.OrdinalIgnoreCase)).ToList();
            if (existingManaged.Count == 0)
            {
                bool isPdf = ExcelReaderService.IsPdfFile(path);
                bool isImage = ExcelReaderService.IsImageFile(path);

                string sheet = inspected.Worksheets.Count > 0
                    ? inspected.Worksheets[0].SheetName
                    : (isPdf ? "PDF Document" : (isImage ? "Image" : "Sheet1"));

                string defaultRange = isPdf
                    ? "All Pages"
                    : (isImage ? "<Full Image>" : "<Used Range>");

                string defaultViewType = (isPdf || isImage) ? "Drafting View" : "Schedule View";
                string baseName = Path.GetFileNameWithoutExtension(path);

                var item = new ManagedScheduleItem
                {
                    IsSelected = true,
                    ViewName = baseName,
                    FilePath = path,
                    FileName = Path.GetFileName(path),
                    SourceType = ExcelReaderService.GetSourceType(path),
                    ScheduleType = (isPdf || isImage) ? "Image" : "Table",
                    WorksheetName = sheet,
                    RangeSelection = defaultRange,
                    PageSelection = isPdf ? "All Pages" : defaultRange,
                    ViewType = defaultViewType,
                    Status = SyncStatus.Ready,
                    StatusMessage = "Staged; ready to apply to Revit model",
                    LastModified = File.GetLastWriteTime(path),
                    AutoSync = true
                };
                AttachItemEvents(item);
                ManagedItems.Add(item);
                SelectedManagedItem = item;
                changedManaged = true;
            }
            else
            {
                foreach (var existing in existingManaged)
                {
                    existing.IsSelected = true;
                    existing.LastModified = File.GetLastWriteTime(path);
                    _syncService.CheckStatus(existing);
                    SelectedManagedItem = existing;
                }
                changedManaged = true;
            }
        }

        if (SelectedImportFile == null)
        {
            SelectedImportFile = ImportedFiles.FirstOrDefault();
        }

        if (changedManaged)
        {
            _syncService.SaveManagedItems(_doc, ManagedItems);
            FilteredManagedItemsView?.Refresh();
        }

        RecalculateMetrics();
    }

    [RelayCommand]
    private void BrowseFiles()
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Source Files (Excel, PDF, or Image)",
            Filter = "Supported Files (*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Excel Files (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|PDF Files (*.pdf)|*.pdf|Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (ofd.ShowDialog() == true)
        {
            AddFiles(ofd.FileNames);
        }
    }

    [RelayCommand]
    private void RemoveFile(object? parameter)
    {
        if (parameter is ExcelSourceFile file)
        {
            ImportedFiles.Remove(file);
            if (SelectedImportFile == file)
            {
                SelectedImportFile = ImportedFiles.FirstOrDefault();
            }
            RecalculateMetrics();
        }
    }

    [RelayCommand]
    private void ClearAllFiles()
    {
        ImportedFiles.Clear();
        SelectedImportFile = null;
        RecalculateMetrics();
    }

    [RelayCommand]
    private void ContinueToWorksheets()
    {
        if (SelectedImportFile == null && ImportedFiles.Count > 0)
        {
            SelectedImportFile = ImportedFiles[0];
        }

        if (SelectedImportFile == null)
        {
            CurrentOperationStatus = "Please import at least one valid Excel file.";
            return;
        }

        // Load worksheets into screen 3
        AvailableWorksheets.Clear();
        foreach (var ws in SelectedImportFile.Worksheets)
        {
            AvailableWorksheets.Add(ws);
        }

        SelectedWorksheet = AvailableWorksheets.FirstOrDefault();
        ScheduleTargetName = Path.GetFileNameWithoutExtension(SelectedImportFile.FileName);

        SelectedTabIndex = 2; // Move to Screen 3
    }

    #endregion

    #region Screen 3: Worksheets & Ranges Commands

    partial void OnSelectedWorksheetChanged(ExcelWorksheetInfo? value)
    {
        if (value == null) return;

        AvailableRanges.Clear();
        AvailableRanges.Add("<Used Range>");
        foreach (var nr in value.NamedRanges)
        {
            AvailableRanges.Add(nr);
        }

        SelectedRange = "<Used Range>";
        ScheduleTargetName = $"{value.SheetName} Schedule";
        LoadPreviewData();
    }

    partial void OnSelectedRangeChanged(string value)
    {
        LoadPreviewData();
    }

    private void LoadPreviewData()
    {
        if (SelectedImportFile == null || SelectedWorksheet == null)
            return;

        PreviewData = _excelReader.ReadPreview(SelectedImportFile.FilePath, SelectedWorksheet.SheetName, SelectedRange);
        if (PreviewData != null && PreviewData.DataTable != null)
        {
            PreviewDataView = PreviewData.DataTable.DefaultView;
            UpdateParameterMappings();
        }
    }

    [RelayCommand]
    private void ContinueToConfigureFromWorksheet()
    {
        if (PreviewData == null || !PreviewData.HasData)
        {
            CurrentOperationStatus = "Selected sheet contains no valid tabular data.";
            return;
        }

        SelectedTabIndex = 3; // Move to Screen 4 (Configure)
    }

    #endregion

    #region Screen 4: Parameter Selection Commands

    [RelayCommand]
    private void AddParameter()
    {
        if (SelectedAvailableParam != null && !SelectedParameters.Contains(SelectedAvailableParam))
        {
            SelectedParameters.Add(SelectedAvailableParam);
        }
    }

    [RelayCommand]
    private void RemoveParameter()
    {
        if (SelectedSelectedParam != null)
        {
            SelectedParameters.Remove(SelectedSelectedParam);
        }
    }

    [RelayCommand]
    private void MoveParameterUp()
    {
        if (SelectedSelectedParam == null) return;
        int idx = SelectedParameters.IndexOf(SelectedSelectedParam);
        if (idx > 0)
        {
            SelectedParameters.Move(idx, idx - 1);
        }
    }

    [RelayCommand]
    private void MoveParameterDown()
    {
        if (SelectedSelectedParam == null) return;
        int idx = SelectedParameters.IndexOf(SelectedSelectedParam);
        if (idx < SelectedParameters.Count - 1)
        {
            SelectedParameters.Move(idx, idx + 1);
        }
    }

    [RelayCommand]
    private void ContinueToMapping()
    {
        UpdateParameterMappings();
        SelectedTabIndex = 4; // Move to Screen 5 (Mapping & Formatting)
    }

    #endregion

    #region Screen 5: Apply & Create Output

    [RelayCommand]
    private void CreateOutput()
    {
        IsBusy = true;
        CurrentOperationStatus = "Generating schedule output...";

        try
        {
            if (SelectedTargetViewType == "Schedule View" && SelectedCategory != null)
            {
                // Native ViewSchedule
                var config = new ScheduleConfiguration
                {
                    ScheduleName = ScheduleTargetName,
                    CategoryName = SelectedCategory.Name,
                    CategoryId = SelectedCategory.CategoryId,
                    BuiltInCategory = SelectedCategory.BuiltInCategory,
                    PresentationMode = SchedulePresentationMode.NativeSchedule,
                    SourceFilePath = SelectedImportFile?.FilePath ?? string.Empty,
                    WorksheetName = SelectedWorksheet?.SheetName ?? string.Empty,
                    RangeSelection = SelectedRange,
                    ViewType = "Schedule View",
                    SelectedFields = SelectedParameters.Select(p => p.Name).ToList(),
                    PrimarySortField = PrimarySortField,
                    SortAscending = SortAscending
                };

                if (_doc != null)
                {
                    var (success, msg, schedule) = _scheduleService.CreateNativeSchedule(_doc, config);
                    if (success && schedule != null)
                    {
                        var newItem = new ManagedScheduleItem
                        {
                            ViewName = schedule.Name,
                            FilePath = config.SourceFilePath,
                            FileName = Path.GetFileName(config.SourceFilePath),
                            WorksheetName = config.WorksheetName,
                            RangeSelection = config.RangeSelection,
                            ViewType = "Schedule View",
                            Status = SyncStatus.Linked,
                            StatusMessage = msg,
                            LastModified = DateTime.Now,
                            LastSynchronized = DateTime.Now,
                            RevitViewId = config.RevitViewId,
                            RevitUniqueId = config.RevitUniqueId
                        };
                        AttachItemEvents(newItem);
                        ManagedItems.Add(newItem);
                        _syncService.SaveManagedItems(_doc, ManagedItems);
                        _logging.LogSuccess("Schedule", "Create Native Schedule", msg);
                        CurrentOperationStatus = msg;
                    }
                    else
                    {
                        _logging.LogError("Schedule", "Create Native Schedule", msg);
                        CurrentOperationStatus = msg;
                    }
                }
                else
                {
                    // Simulated create
                    var sampleItem = new ManagedScheduleItem
                    {
                        ViewName = ScheduleTargetName,
                        FilePath = config.SourceFilePath,
                        FileName = Path.GetFileName(config.SourceFilePath),
                        WorksheetName = config.WorksheetName,
                        RangeSelection = config.RangeSelection,
                        ViewType = "Schedule View",
                        Status = SyncStatus.Linked,
                        StatusMessage = "Created native schedule (simulation).",
                        LastModified = DateTime.Now,
                        LastSynchronized = DateTime.Now
                    };
                    AttachItemEvents(sampleItem);
                    ManagedItems.Add(sampleItem);
                    _logging.LogSuccess("Schedule", "Simulate Create", $"Schedule '{ScheduleTargetName}' added to managed list.");
                    CurrentOperationStatus = "Schedule added to managed list.";
                }
            }
            else if (SelectedTargetViewType == "Legend View")
            {
                // Genuine Legend View
                var matrix = _excelReader.ReadCellMatrix(
                    SelectedImportFile?.FilePath ?? string.Empty,
                    SelectedWorksheet?.SheetName ?? string.Empty,
                    SelectedRange);

                if (_doc != null)
                {
                    var (success, msg, view) = _tableGraphics.CreateTableLegendView(
                        _doc,
                        ScheduleTargetName,
                        matrix,
                        BlackAndWhiteFormatting,
                        ViewScaleValue);

                    if (success && view != null)
                    {
#if REVIT2024_OR_GREATER
                        long vid = view.Id.Value;
#else
                        long vid = view.Id.IntegerValue;
#endif
                        var newItem = new ManagedScheduleItem
                        {
                            ViewName = view.Name,
                            FilePath = SelectedImportFile?.FilePath ?? string.Empty,
                            FileName = SelectedImportFile?.FileName ?? string.Empty,
                            WorksheetName = SelectedWorksheet?.SheetName ?? string.Empty,
                            RangeSelection = SelectedRange,
                            ViewType = "Legend View",
                            Status = SyncStatus.Linked,
                            StatusMessage = msg,
                            LastModified = DateTime.Now,
                            LastSynchronized = DateTime.Now,
                            RevitViewId = vid,
                            RevitUniqueId = view.UniqueId,
                            BlackAndWhite = BlackAndWhiteFormatting,
                            ViewScale = ViewScaleValue
                        };
                        AttachItemEvents(newItem);
                        ManagedItems.Add(newItem);
                        _syncService.SaveManagedItems(_doc, ManagedItems);
                        _logging.LogSuccess("Graphics", "Create Legend View", msg);
                        CurrentOperationStatus = msg;
                    }
                    else
                    {
                        _logging.LogError("Graphics", "Create Legend View", msg);
                        CurrentOperationStatus = msg;
                    }
                }
                else
                {
                    var newItem = new ManagedScheduleItem
                    {
                        ViewName = ScheduleTargetName,
                        FilePath = SelectedImportFile?.FilePath ?? string.Empty,
                        FileName = SelectedImportFile?.FileName ?? string.Empty,
                        WorksheetName = SelectedWorksheet?.SheetName ?? string.Empty,
                        RangeSelection = SelectedRange,
                        ViewType = "Legend View",
                        Status = SyncStatus.Linked,
                        StatusMessage = "Legend view created (simulation).",
                        LastModified = DateTime.Now,
                        LastSynchronized = DateTime.Now,
                        BlackAndWhite = BlackAndWhiteFormatting,
                        ViewScale = ViewScaleValue
                    };
                    AttachItemEvents(newItem);
                    ManagedItems.Add(newItem);
                    _logging.LogSuccess("Graphics", "Simulate Create", $"Legend '{ScheduleTargetName}' added to managed list.");
                    CurrentOperationStatus = "Legend view created.";
                }
            }
            else
            {
                // Presentation Graphical Drafting View
                var matrix = _excelReader.ReadCellMatrix(
                    SelectedImportFile?.FilePath ?? string.Empty,
                    SelectedWorksheet?.SheetName ?? string.Empty,
                    SelectedRange);

                if (_doc != null)
                {
                    var (success, msg, view) = _tableGraphics.CreateTableDraftingView(
                        _doc,
                        ScheduleTargetName,
                        matrix,
                        BlackAndWhiteFormatting,
                        ViewScaleValue);

                    if (success && view != null)
                    {
#if REVIT2024_OR_GREATER
                        long vid = view.Id.Value;
#else
                        long vid = view.Id.IntegerValue;
#endif
                        var newItem = new ManagedScheduleItem
                        {
                            ViewName = view.Name,
                            FilePath = SelectedImportFile?.FilePath ?? string.Empty,
                            FileName = SelectedImportFile?.FileName ?? string.Empty,
                            WorksheetName = SelectedWorksheet?.SheetName ?? string.Empty,
                            RangeSelection = SelectedRange,
                            ViewType = "Drafting View",
                            Status = SyncStatus.Linked,
                            StatusMessage = msg,
                            LastModified = DateTime.Now,
                            LastSynchronized = DateTime.Now,
                            RevitViewId = vid,
                            RevitUniqueId = view.UniqueId,
                            BlackAndWhite = BlackAndWhiteFormatting,
                            ViewScale = ViewScaleValue
                        };
                        AttachItemEvents(newItem);
                        ManagedItems.Add(newItem);
                        _syncService.SaveManagedItems(_doc, ManagedItems);
                        _logging.LogSuccess("Graphics", "Create Table View", msg);
                        CurrentOperationStatus = msg;
                    }
                    else
                    {
                        _logging.LogError("Graphics", "Create Table View", msg);
                        CurrentOperationStatus = msg;
                    }
                }
                else
                {
                    var newItem = new ManagedScheduleItem
                    {
                        ViewName = ScheduleTargetName,
                        FilePath = SelectedImportFile?.FilePath ?? string.Empty,
                        FileName = SelectedImportFile?.FileName ?? string.Empty,
                        WorksheetName = SelectedWorksheet?.SheetName ?? string.Empty,
                        RangeSelection = SelectedRange,
                        ViewType = "Drafting View",
                        Status = SyncStatus.Linked,
                        StatusMessage = "Drafting view table created (simulation).",
                        LastModified = DateTime.Now,
                        LastSynchronized = DateTime.Now,
                        BlackAndWhite = BlackAndWhiteFormatting,
                        ViewScale = ViewScaleValue
                    };
                    AttachItemEvents(newItem);
                    ManagedItems.Add(newItem);
                    _logging.LogSuccess("Graphics", "Simulate Create", $"View '{ScheduleTargetName}' added to managed list.");
                    CurrentOperationStatus = "Table view created.";
                }
            }

            RecalculateMetrics();
            SelectedTabIndex = 5; // Navigate to Manage & Sync grid
        }
        catch (Exception ex)
        {
            CurrentOperationStatus = $"Error: {ex.Message}";
            _logging.LogError("Workflow", "Create Output", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    #endregion

    #region Screen 6: Manage & Sync Commands

    [RelayCommand]
    private void RefreshSources()
    {
        IsBusy = true;
        CurrentOperationStatus = "Inspecting source files...";

        foreach (var item in ManagedItems)
        {
            _syncService.CheckStatus(item);
        }

        RecalculateMetrics();
        FilteredManagedItemsView?.Refresh();
        IsBusy = false;
        CurrentOperationStatus = "Source statuses refreshed.";
        _logging.LogInfo("Manage", "Refresh", "Refreshed timestamps and link status for all sources.");
    }

    [RelayCommand]
    private void UpdateSelected()
    {
        var selected = ManagedItems.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0 && SelectedManagedItem != null)
        {
            selected.Add(SelectedManagedItem);
        }

        if (selected.Count == 0)
        {
            CurrentOperationStatus = "No items selected to update.";
            return;
        }

        ExecuteBatchUpdate(selected);
    }

    [RelayCommand]
    private void UpdateAll()
    {
        if (ManagedItems.Count == 0) return;
        ExecuteBatchUpdate(ManagedItems.ToList());
    }

    private void ExecuteBatchUpdate(List<ManagedScheduleItem> items)
    {
        var currentDoc = RevitContext.ActiveDocument ?? _doc;
        try
        {
            IsBusy = true;
            CurrentOperationStatus = $"Applying {items.Count} view(s) to current Revit model...";

            var result = _batchService.UpdateBatch(currentDoc, items);

            _syncService.SaveManagedItems(currentDoc, ManagedItems);
            RecalculateMetrics();
            FilteredManagedItemsView?.Refresh();

            RefreshRevitActiveView(currentDoc, result.LastAppliedViewId);

            CurrentOperationStatus = result.SummaryMessage;

            if (result.FailedCount > 0)
            {
                _logging.LogWarning("Batch", "Update Batch", result.SummaryMessage);
            }
            else
            {
                _logging.LogSuccess("Batch", "Update Batch", result.SummaryMessage);
            }
        }
        catch (Exception ex)
        {
            CurrentOperationStatus = $"Operation failed: {ex.Message}";
            _logging.LogError("Batch", "Update Exception", ex.ToString());
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void DuplicateSelected()
    {
        if (SelectedManagedItem == null) return;
        var clone = _batchService.DuplicateItem(SelectedManagedItem);
        AttachItemEvents(clone);
        ManagedItems.Add(clone);
        _syncService.SaveManagedItems(_doc, ManagedItems);
        RecalculateMetrics();
        _logging.LogInfo("Manage", "Duplicate", $"Duplicated configuration: {clone.ViewName}");
    }

    [RelayCommand]
    private void RelinkSelected()
    {
        if (SelectedManagedItem == null) return;

        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Relink Source File for '{SelectedManagedItem.ViewName}'",
            Filter = "Supported Files (*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Excel Files (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|PDF Files (*.pdf)|*.pdf|Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All Files (*.*)|*.*",
            Multiselect = false
        };

        if (ofd.ShowDialog() == true)
        {
            string oldPath = SelectedManagedItem.FilePath;
            SelectedManagedItem.FilePath = ofd.FileName;
            SelectedManagedItem.FileName = Path.GetFileName(ofd.FileName);
            SelectedManagedItem.SourceType = ExcelReaderService.GetSourceType(ofd.FileName);
            if (!ExcelReaderService.IsExcelFile(ofd.FileName))
                SelectedManagedItem.ScheduleType = "Image";
            RevalidateWorksheetAndRegion(SelectedManagedItem, oldPath);
            _syncService.CheckStatus(SelectedManagedItem);
            _syncService.SaveManagedItems(_doc, ManagedItems);
            RecalculateMetrics();
            _logging.LogSuccess("Manage", "Relink", $"Relinked '{SelectedManagedItem.ViewName}' to {ofd.FileName}");
        }
    }

    [RelayCommand]
    private void OpenSourceFile()
    {
        if (SelectedManagedItem != null)
        {
            _batchService.OpenSourceFile(SelectedManagedItem);
        }
    }

    [RelayCommand]
    private void OpenSourceFolder()
    {
        if (SelectedManagedItem != null)
        {
            _batchService.OpenSourceFolder(SelectedManagedItem);
        }
    }

    [RelayCommand]
    private void UnlinkSelected()
    {
        if (SelectedManagedItem == null) return;
        SelectedManagedItem.Status = SyncStatus.Unlinked;
        SelectedManagedItem.StatusMessage = "Link removed; Revit view preserved.";
        ManagedItems.Remove(SelectedManagedItem);
        _syncService.SaveManagedItems(_doc, ManagedItems);
        RecalculateMetrics();
        _logging.LogInfo("Manage", "Unlink", $"Unlinked '{SelectedManagedItem.ViewName}'.");
    }

    [RelayCommand]
    private void DeleteManagedOutput()
    {
        if (SelectedManagedItem == null) return;

        if (_doc != null && SelectedManagedItem.RevitViewId > 0)
        {
            try
            {
#if REVIT2024_OR_GREATER
                var vid = new ElementId(SelectedManagedItem.RevitViewId);
#else
                var vid = new ElementId((int)SelectedManagedItem.RevitViewId);
#endif
                using var trans = new Transaction(_doc, $"Delete SmartSchedule View: {SelectedManagedItem.ViewName}");
                trans.Start();
                _doc.Delete(vid);
                trans.Commit();
                _logging.LogInfo("Revit", "Delete View", $"Deleted view '{SelectedManagedItem.ViewName}' from project.");
            }
            catch (Exception ex)
            {
                _logging.LogError("Revit", "Delete View", $"Failed to delete view from model: {ex.Message}");
            }
        }

        ManagedItems.Remove(SelectedManagedItem);
        _syncService.SaveManagedItems(_doc, ManagedItems);
        RecalculateMetrics();
    }

    [RelayCommand]
    private void SelectAllManaged(bool select)
    {
        foreach (var item in ManagedItems)
        {
            item.IsSelected = select;
        }
        RecalculateMetrics();
    }

    #endregion

    #region Screen 7: Settings Commands

    [RelayCommand]
    private void SaveSettings()
    {
        CurrentOperationStatus = "Settings saved.";
        _logging.LogInfo("Settings", "Save", "Configuration preferences updated.");
    }

    [RelayCommand]
    private void OpenSettings()
    {
        try
        {
            var owner = ResolveDialogOwner();
            var vm = new SettingsViewModel(_doc);
            var win = new Views.SettingsWindow(vm);
            if (owner != null)
            {
                win.Owner = owner;
            }
            bool? result = win.ShowDialog();
            if (result == true)
            {
                CurrentOperationStatus = "SmartSchedule settings saved.";
                _logging.LogSuccess("Settings", "Update", "Advanced mapping settings saved.");
            }
        }
        catch (Exception ex)
        {
            _logging.LogError("Settings", "OpenSettings", ex.Message);
            LoggingService.LogException("Settings", ex);
            CurrentOperationStatus = $"Error opening settings: {ex.Message}";
        }
    }

    #endregion

    #region TableGen Master Actions

    /// <summary>
    /// Resolves the Add Tables dialog owner window safely.
    /// In Revit 2023 and 2024 the process runs on .NET Framework 4.8 where
    /// <see cref="System.Windows.Application.Current"/> is null because Revit
    /// does not create a WPF Application object.  Accessing .Windows on null
    /// throws NullReferenceException, which was the root cause of the failure.
    /// </summary>
    private static System.Windows.Window? ResolveDialogOwner()
    {
        // Guard: Application.Current is null in .NET Framework 4.8 Revit hosts.
        var app = System.Windows.Application.Current;
        if (app != null)
        {
            // .NET 8 hosts (Revit 2025+): enumerate live windows.
            foreach (System.Windows.Window w in app.Windows)
            {
                if (w is Views.SmartScheduleView ssv && ssv.IsVisible)
                    return ssv;
            }
            var main = app.MainWindow;
            if (main != null && main.IsVisible)
                return main;
        }

        // .NET Framework 4.8 hosts (Revit 2023/2024): no Application object.
        // Fall back to walking the active WPF window list via the dispatcher.
        if (System.Windows.Threading.Dispatcher.CurrentDispatcher != null)
        {
            // Try to find a SmartScheduleView via PresentationSource
            foreach (System.Windows.PresentationSource ps in
                System.Windows.PresentationSource.CurrentSources)
            {
                if (ps.RootVisual is Views.SmartScheduleView ssv && ssv.IsVisible)
                    return ssv;
            }
        }

        return null;
    }

    [RelayCommand]
    private void AddTables()
    {
        try
        {
            LoggingService.LogDiagnostic("AddTables", "Constructing AddTablesViewModel...");
            var vm = new AddTablesViewModel(_doc, _excelReader, _scheduleService, _tableGraphics, _logging);

            LoggingService.LogDiagnostic("AddTables", "Constructing AddTablesDialog...");
            var dlg = new Views.AddTablesDialog(vm);

            // Resolve owner safely across all supported Revit host frameworks.
            var owner = ResolveDialogOwner();
            LoggingService.LogDiagnostic("AddTables", $"Resolved owner window: {(owner != null ? owner.GetType().Name : "null — using CenterScreen")}.");

            if (owner != null)
            {
                dlg.Owner = owner;
            }
            else
            {
                dlg.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;
            }

            LoggingService.LogDiagnostic("AddTables", "Calling ShowDialog()...");
            bool? result = dlg.ShowDialog();
            LoggingService.LogDiagnostic("AddTables", $"ShowDialog() returned: {result}.");

            if (result == true && vm.CreatedItems.Count > 0)
            {
                ElementId? lastViewId = null;
                foreach (var item in vm.CreatedItems)
                {
                    item.IsSelected = true;
                    AttachItemEvents(item);
                    ManagedItems.Add(item);
                    SelectedManagedItem = item;
                    if (item.RevitViewId > 0)
                    {
#if REVIT2024_OR_GREATER
                        lastViewId = new ElementId(item.RevitViewId);
#else
                        lastViewId = new ElementId((int)item.RevitViewId);
#endif
                    }
                }
                _syncService.SaveManagedItems(_doc, ManagedItems);
                RecalculateMetrics();
                FilteredManagedItemsView?.Refresh();
                RefreshRevitActiveView(_doc, lastViewId);
                CurrentOperationStatus = $"Added {vm.CreatedItems.Count} item(s).";
                _logging.LogSuccess("AddTables", "Create", $"Added {vm.CreatedItems.Count} item(s) successfully.");
            }
            else if (result == false)
            {
                LoggingService.LogDiagnostic("AddTables", "User cancelled the Add Tables dialog.");
            }
        }
        catch (Exception ex)
        {
            // Log full exception — type, message, and stack — not merely the message.
            LoggingService.LogDiagnostic(
                "AddTables",
                $"Add Tables dialog failed with {ex.GetType().FullName}: {ex.Message}",
                ex);
            _logging.LogError("AddTables", "Dialog", $"{ex.GetType().Name}: {ex.Message}");
            CurrentOperationStatus = "Add Tables could not open. See log for details.";
        }
    }

    [RelayCommand]
    private void UpdateViews()
    {
        UpdateSelected();
    }

    [RelayCommand]
    private void DuplicateViews()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            targets.Add(SelectedManagedItem);
        }

        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items selected to duplicate.";
            return;
        }

        foreach (var item in targets)
        {
            var clone = _batchService.DuplicateItem(item);
            AttachItemEvents(clone);
            ManagedItems.Add(clone);
        }

        _syncService.SaveManagedItems(_doc, ManagedItems);
        RecalculateMetrics();
        FilteredManagedItemsView?.Refresh();
        CurrentOperationStatus = $"Duplicated {targets.Count} item(s).";
    }

    [RelayCommand]
    private void AbsoluteRelativePath()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            targets.Add(SelectedManagedItem);
        }

        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items selected to toggle path format.";
            return;
        }

        string docPath = _doc?.PathName ?? string.Empty;
        string docDir = !string.IsNullOrWhiteSpace(docPath) ? (Path.GetDirectoryName(docPath) ?? string.Empty) : string.Empty;

        foreach (var item in targets)
        {
            if (string.IsNullOrWhiteSpace(item.FilePath)) continue;

            if (!string.IsNullOrWhiteSpace(docDir) && Path.IsPathRooted(item.FilePath))
            {
                try
                {
                    var docUri = new Uri(docDir.EndsWith(Path.DirectorySeparatorChar.ToString()) ? docDir : docDir + Path.DirectorySeparatorChar);
                    var fileUri = new Uri(item.FilePath);
                    var relUri = docUri.MakeRelativeUri(fileUri);
                    item.FilePath = Uri.UnescapeDataString(relUri.ToString().Replace('/', Path.DirectorySeparatorChar));
                }
                catch { }
            }
            else if (!string.IsNullOrWhiteSpace(docDir) && !Path.IsPathRooted(item.FilePath))
            {
                try
                {
                    item.FilePath = Path.GetFullPath(Path.Combine(docDir, item.FilePath));
                }
                catch { }
            }
        }

        _syncService.SaveManagedItems(_doc, ManagedItems);
        FilteredManagedItemsView?.Refresh();
        CurrentOperationStatus = $"Toggled path format for {targets.Count} item(s).";
    }

    [RelayCommand]
    private void OpenFiles()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            targets.Add(SelectedManagedItem);
        }

        foreach (var item in targets)
        {
            _batchService.OpenSourceFile(item);
        }
    }

    [RelayCommand]
    private void OpenFolders()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            targets.Add(SelectedManagedItem);
        }

        foreach (var item in targets)
        {
            _batchService.OpenSourceFolder(item);
        }
    }

    [RelayCommand]
    private void DeleteViews()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            targets.Add(SelectedManagedItem);
        }

        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items selected to delete.";
            return;
        }

        if (_doc != null)
        {
            var viewIdsToDelete = targets
                .Where(t => t.RevitViewId > 0)
#if REVIT2024_OR_GREATER
                .Select(t => new ElementId(t.RevitViewId))
#else
                .Select(t => new ElementId((int)t.RevitViewId))
#endif
                .ToList();

            if (viewIdsToDelete.Count > 0)
            {
                try
                {
                    using var trans = new Transaction(_doc, $"Delete {viewIdsToDelete.Count} SmartSchedule View(s)");
                    trans.Start();
                    _doc.Delete(viewIdsToDelete);
                    trans.Commit();
                }
                catch (Exception ex)
                {
                    _logging.LogError("Revit", "Delete Views", ex.Message);
                }
            }
        }

        foreach (var item in targets)
        {
            ManagedItems.Remove(item);
        }

        _syncService.SaveManagedItems(_doc, ManagedItems);
        RecalculateMetrics();
        FilteredManagedItemsView?.Refresh();
        CurrentOperationStatus = $"Deleted {targets.Count} item(s).";
    }

    // ───────────────────────────── Reload From ────────────────────────────────

    /// <summary>
    /// Reload From: relink one selected entry to a new file (file picker) or
    /// relink multiple selected entries by matching filenames inside a chosen folder.
    /// </summary>
    [RelayCommand]
    private void ReloadFrom()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
            targets.Add(SelectedManagedItem);

        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items selected for Reload From.";
            return;
        }

        if (targets.Count == 1)
        {
            ReloadFromSingleItem(targets[0]);
        }
        else
        {
            ReloadFromMultipleItems(targets);
        }
    }

    private void ReloadFromSingleItem(ManagedScheduleItem item)
    {
        // Build a filter based on the item's current source type
        string filter = BuildFileFilter(item);

        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Reload From — select replacement source file for '{item.ViewName}'",
            Filter = filter,
            Multiselect = false
        };

        // Seed the picker in the item's current folder if it exists
        string? existingDir = string.IsNullOrWhiteSpace(item.FilePath) ? null : Path.GetDirectoryName(item.FilePath);
        if (!string.IsNullOrEmpty(existingDir) && Directory.Exists(existingDir))
            ofd.InitialDirectory = existingDir;

        if (ofd.ShowDialog() != true)
            return;

        string newPath = ofd.FileName;
        if (!File.Exists(newPath))
        {
            CurrentOperationStatus = "Reload From: selected file does not exist.";
            return;
        }

        if (!IsCompatibleSourceFile(item, newPath))
        {
            CurrentOperationStatus = $"Reload From: '{Path.GetFileName(newPath)}' is not a supported source type for this entry.";
            return;
        }

        string oldPath = item.FilePath;
        item.FilePath = newPath;
        item.FileName = Path.GetFileName(newPath);

        // Revalidate worksheet/region when file changes
        if (!string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
            RevalidateWorksheetAndRegion(item, oldPath);

        _syncService.CheckStatus(item);
        _syncService.SaveManagedItems(_doc, ManagedItems);
        FilteredManagedItemsView?.Refresh();
        CurrentOperationStatus = $"Relinked '{item.ViewName}' → {newPath}";
        _logging.LogSuccess("Manage", "Reload From", $"'{item.ViewName}' relinked from '{oldPath}' to '{newPath}'.");
    }

    private void ReloadFromMultipleItems(List<ManagedScheduleItem> items)
    {
        // Open folder picker (use FolderBrowserDialog via compatibility shim)
        string? newFolder = PickFolder("Reload From — select the folder containing replacement source files");
        if (string.IsNullOrEmpty(newFolder) || !Directory.Exists(newFolder))
            return;

        int succeeded = 0, skipped = 0, failed = 0;
        var failures = new List<string>();

        foreach (var item in items)
        {
            try
            {
                string? originalFileName = string.IsNullOrWhiteSpace(item.FilePath)
                    ? null
                    : Path.GetFileName(item.FilePath);

                if (string.IsNullOrEmpty(originalFileName))
                {
                    failures.Add($"{item.ViewName}: no original filename stored.");
                    failed++;
                    continue;
                }

                string candidate = Path.Combine(newFolder, originalFileName);

                if (!File.Exists(candidate))
                {
                    failures.Add($"{item.ViewName}: '{originalFileName}' not found in selected folder.");
                    failed++;
                    continue;
                }

                if (!IsCompatibleSourceFile(item, candidate))
                {
                    failures.Add($"{item.ViewName}: '{originalFileName}' is not a supported source type.");
                    failed++;
                    continue;
                }

                string oldPath = item.FilePath;
                item.FilePath = candidate;
                item.FileName = originalFileName!;

                if (!string.Equals(oldPath, candidate, StringComparison.OrdinalIgnoreCase))
                    RevalidateWorksheetAndRegion(item, oldPath);

                _syncService.CheckStatus(item);
                succeeded++;
                _logging.LogSuccess("Manage", "Reload From", $"'{item.ViewName}' relinked to '{candidate}'.");
            }
            catch (Exception ex)
            {
                failures.Add($"{item.ViewName}: {ex.Message}");
                failed++;
            }
        }

        _syncService.SaveManagedItems(_doc, ManagedItems);
        FilteredManagedItemsView?.Refresh();
        RecalculateMetrics();

        string summary = $"Reload From complete: {succeeded} relinked, {failed} failed, {skipped} skipped.";
        if (failures.Count > 0)
            summary += $" Issues: {string.Join(" | ", failures.Take(3))}{(failures.Count > 3 ? $" (+{failures.Count - 3} more)" : string.Empty)}";
        CurrentOperationStatus = summary;
    }

    /// <summary>
    /// Revalidates the worksheet/region selection when the source file changes.
    /// If the current worksheet no longer exists in the new file, resets to the first sheet.
    /// If the region/named range no longer exists on that sheet, resets to &lt;Used Range&gt;.
    /// </summary>
    private void RevalidateWorksheetAndRegion(ManagedScheduleItem item, string oldPath)
    {
        string ext = Path.GetExtension(item.FilePath).ToLowerInvariant();
        bool isExcel = ext == ".xlsx" || ext == ".xlsm" || ext == ".csv";

        if (!isExcel) return; // Word/PDF — no worksheet to revalidate

        try
        {
            var inspected = _excelReader.InspectFile(item.FilePath);
            if (!inspected.IsValid || inspected.Worksheets.Count == 0) return;

            var sheetNames = inspected.Worksheets.Select(w => w.SheetName).ToList();

            // Check if current sheet still exists
            bool worksheetStillValid = sheetNames.Any(s =>
                string.Equals(s, item.WorksheetName, StringComparison.OrdinalIgnoreCase));

            if (!worksheetStillValid)
            {
                string oldSheet = item.WorksheetName;
                item.WorksheetName = sheetNames[0];
                _logging.LogInfo("Manage", "Reload From",
                    $"'{item.ViewName}': worksheet '{oldSheet}' not found in new file; reset to '{item.WorksheetName}'.");
            }

            // Check if the region/range still exists on the (possibly new) sheet
            if (!string.Equals(item.RangeSelection, "<Used Range>", StringComparison.OrdinalIgnoreCase))
            {
                var sheet = inspected.Worksheets.FirstOrDefault(w =>
                    string.Equals(w.SheetName, item.WorksheetName, StringComparison.OrdinalIgnoreCase));

                bool rangeStillValid = sheet != null &&
                    sheet.NamedRanges.Any(r =>
                        string.Equals(r, item.RangeSelection, StringComparison.OrdinalIgnoreCase));

                if (!rangeStillValid)
                {
                    string oldRange = item.RangeSelection;
                    item.RangeSelection = "<Used Range>";
                    _logging.LogInfo("Manage", "Reload From",
                        $"'{item.ViewName}': range '{oldRange}' not found in new file; reset to '<Used Range>'.");
                }
            }
        }
        catch (Exception ex)
        {
            _logging.LogError("Manage", "Reload From Revalidate", ex.Message);
        }
    }

    private static string BuildFileFilter(ManagedScheduleItem item)
    {
        return "Supported Files (*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Excel Files (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|PDF Files (*.pdf)|*.pdf|Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All Files (*.*)|*.*";
    }

    private static bool IsCompatibleSourceFile(ManagedScheduleItem item, string filePath)
    {
        return ExcelReaderService.IsSupportedSourceFile(filePath);
    }

    /// <summary>
    /// Shows a folder picker. Implemented via OpenFileDialog with CheckFileExists=false so the
    /// user can type or navigate to any folder; the directory portion is extracted as the result.
    /// No extra assembly references are needed, and this works on both .NET 4.8 and .NET 8+.
    /// </summary>
    private static string? PickFolder(string description)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = description,
            // Placeholder filename — user clears this and navigates to the target folder
            FileName = "(navigate to folder, then click Open)",
            Filter = "All files (*.*)|*.*",
            CheckFileExists = false,
            CheckPathExists = false,
            ValidateNames = false,
            Multiselect = false
        };

        if (dlg.ShowDialog() != true)
            return null;

        // Return the directory containing the typed/navigated filename
        string? dir = Path.GetDirectoryName(dlg.FileName);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            return dir;

        // If the user typed just a directory path in the filename box
        if (Directory.Exists(dlg.FileName))
            return dlg.FileName;

        return null;
    }



    // ─────────────────────────── Unlink View ──────────────────────────────────

    /// <summary>
    /// Unlink View: removes the SmartSchedule managed entry (and its persisted record)
    /// without deleting the underlying Revit view or the source file.
    /// </summary>
    [RelayCommand]
    private void UnlinkView()
    {
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
            targets.Add(SelectedManagedItem);

        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items selected for Unlink View.";
            return;
        }

        // Confirmation dialog
        string confirmMsg = targets.Count == 1
            ? $"Unlink '{targets[0].ViewName}' from SmartSchedule?\n\nThe Revit view and source file will NOT be deleted."
            : $"Unlink {targets.Count} selected items from SmartSchedule?\n\nTheir Revit views and source files will NOT be deleted.";

        var result = System.Windows.MessageBox.Show(
            confirmMsg,
            "Confirm Unlink View",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);

        if (result != System.Windows.MessageBoxResult.Yes)
            return;

        int succeeded = 0, failed = 0;
        var toRemove = new List<ManagedScheduleItem>();

        foreach (var item in targets)
        {
            try
            {
                // Validate that the Revit view identifier is stale / already gone — safe either way
                if (_doc != null && _doc.IsValidObject && item.RevitViewId > 0)
                {
                    // Just verify — we do NOT delete the view
                    try
                    {
#if REVIT2024_OR_GREATER
                        var eid = new ElementId(item.RevitViewId);
#else
                        var eid = new ElementId((int)item.RevitViewId);
#endif
                        // doc.GetElement is safe (returns null if missing — no exception)
                        _doc.GetElement(eid); // intentionally ignored — just confirms ID is valid
                    }
                    catch { /* stale ID is fine — we are unlinking, not deleting */ }
                }

                item.Status = SyncStatus.Unlinked;
                item.StatusMessage = "Unlinked from SmartSchedule; Revit view preserved.";
                toRemove.Add(item);
                succeeded++;
                _logging.LogInfo("Manage", "Unlink View", $"Unlinked '{item.ViewName}' (RevitViewId={item.RevitViewId}).");
            }
            catch (Exception ex)
            {
                item.Status = SyncStatus.Failed;
                item.StatusMessage = $"Unlink failed: {ex.Message}";
                failed++;
                _logging.LogError("Manage", "Unlink View", $"'{item.ViewName}': {ex.Message}");
            }
        }

        // Remove all successfully unlinked items atomically after iteration
        foreach (var item in toRemove)
            ManagedItems.Remove(item);

        _syncService.SaveManagedItems(_doc, ManagedItems);
        RecalculateMetrics();
        FilteredManagedItemsView?.Refresh();

        string status = failed == 0
            ? $"Unlinked {succeeded} item(s). Revit views and source files are unchanged."
            : $"Unlinked {succeeded} item(s); {failed} failed — see log for details.";
        CurrentOperationStatus = status;
    }

    // ─────────────────────── Rename View in Revit ─────────────────────────────

    /// <summary>
    /// Called when the user edits the View Name column directly in the grid.
    /// Renames the actual Revit view (if linked) and persists the new name.
    /// </summary>
    [RelayCommand]
    private void RenameViewInRevit(ManagedScheduleItem? item)
    {
        if (item == null) return;
        if (string.IsNullOrWhiteSpace(item.ViewName))
        {
            CurrentOperationStatus = "View name cannot be empty.";
            return;
        }

        if (_doc == null || !_doc.IsValidObject || item.RevitViewId <= 0)
        {
            // No Revit link — just persist the display name
            _syncService.SaveManagedItems(_doc, ManagedItems);
            CurrentOperationStatus = $"View name updated to '{item.ViewName}' (no Revit view linked).";
            return;
        }

        try
        {
#if REVIT2024_OR_GREATER
            var eid = new ElementId(item.RevitViewId);
#else
            var eid = new ElementId((int)item.RevitViewId);
#endif
            var view = _doc.GetElement(eid) as View
                    ?? (_doc.GetElement(item.RevitUniqueId) as View);

            if (view == null)
            {
                CurrentOperationStatus = $"Revit view (ID={item.RevitViewId}) not found; name updated locally only.";
                _syncService.SaveManagedItems(_doc, ManagedItems);
                return;
            }

            if (string.Equals(view.Name, item.ViewName, StringComparison.Ordinal))
            {
                CurrentOperationStatus = $"View name unchanged: '{item.ViewName}'.";
                return;
            }

            using var trans = new Transaction(_doc, $"Rename SmartSchedule View to '{item.ViewName}'");
            trans.Start();
            view.Name = item.ViewName;
            trans.Commit();

            // Re-read the actual name from Revit (it may have been adjusted for uniqueness)
            item.ViewName = view.Name;
            _syncService.SaveManagedItems(_doc, ManagedItems);
            FilteredManagedItemsView?.Refresh();
            CurrentOperationStatus = $"Revit view renamed to '{view.Name}'.";
            _logging.LogSuccess("Manage", "Rename View", $"View renamed to '{view.Name}'.");
        }
        catch (Exception ex)
        {
            CurrentOperationStatus = $"Rename failed: {ex.Message}";
            _logging.LogError("Manage", "Rename View", ex.Message);
        }
    }

    // ──────────────────── Schedule Type change helper ─────────────────────────

    /// <summary>
    /// Called when the ScheduleType cell value changes in the grid.
    /// Enforces that Word/PDF files cannot use Table mode, then persists.
    /// </summary>
    [RelayCommand]
    private void UpdateScheduleType(ManagedScheduleItem? item)
    {
        if (item == null) return;

        string ext = Path.GetExtension(item.FilePath ?? string.Empty).ToLowerInvariant();
        bool isExcel = ext == ".xlsx" || ext == ".xlsm" || ext == ".csv";

        if (!isExcel && item.ScheduleType == "Table")
        {
            // Revert — Word/PDF cannot be Table
            item.ScheduleType = "Image";
            CurrentOperationStatus = $"Word and PDF sources only support Image mode. Reverted for '{item.ViewName}'.";
        }

        _syncService.SaveManagedItems(_doc, ManagedItems);
        FilteredManagedItemsView?.Refresh();
    }

    // ─────────────────────── DPI change helper ────────────────────────────────

    /// <summary>Persists DPI changes after the user edits the DPI cell.</summary>
    [RelayCommand]
    private void UpdateDpi(ManagedScheduleItem? item)
    {
        if (item == null) return;
        if (item.Dpi < 72) item.Dpi = 72;
        if (item.Dpi > 1200) item.Dpi = 1200;
        _syncService.SaveManagedItems(_doc, ManagedItems);
    }

    [RelayCommand]
    private void UpdateModel()
    {
        if (IsBusy) return;
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            targets.Add(SelectedManagedItem);
        }
        if (targets.Count == 0 && ManagedItems.Count > 0)
        {
            targets.AddRange(ManagedItems);
        }
        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items selected. Select spreadsheet rows/sources before updating the model.";
            return;
        }
        if (_doc == null || !_doc.IsValidObject || _doc.IsReadOnly || _parameterUpdateExternalEvent == null || _parameterUpdateHandler == null)
        {
            CurrentOperationStatus = "No valid writable Revit document is available for parameter updates.";
            return;
        }

        // Also update the views in the Revit model so both views and parameters reflect the latest files
        ExecuteBatchUpdate(targets);

        var batch = new ParameterUpdateBatchRequest();
        foreach (var item in targets)
        {
            if (string.IsNullOrWhiteSpace(item.FilePath) || !File.Exists(item.FilePath)) continue;
            if (!ExcelReaderService.IsExcelFile(item.FilePath)) continue;
            var data = _excelReader.ReadPreview(item.FilePath, item.WorksheetName, item.RangeSelection);
            if (!data.HasData) continue;

            var mappings = _parameterService.AutoMapColumns(data.ColumnNames, AvailableParameters);
            foreach (var mapping in mappings)
            {
                var parameter = AvailableParameters.FirstOrDefault(p =>
                    string.Equals(p.Name, mapping.DestinationParameter, StringComparison.OrdinalIgnoreCase));
                if (parameter != null) mapping.IsReadOnly = parameter.IsReadOnly;
            }

            string keyColumn = data.ColumnNames.FirstOrDefault(c =>
                string.Equals(c, "Mark", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c, "Element Id", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c, "Id", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c, "UniqueId", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c, "Unique Id", StringComparison.OrdinalIgnoreCase)) ?? data.ColumnNames.FirstOrDefault() ?? "Mark";

            batch.Requests.Add(new ParameterUpdateRequest
            {
                Document = _doc,
                Category = SelectedCategory?.BuiltInCategory ?? BuiltInCategory.INVALID,
                KeyColumn = keyColumn,
                Mappings = mappings,
                Data = data
            });
        }

        if (batch.Requests.Count == 0)
        {
            return;
        }

        IsBusy = true;
        CurrentOperationStatus = "Queued parameter update on the Revit API context...";
        _parameterUpdateHandler.Request = null;
        _parameterUpdateHandler.BatchRequest = batch;
        var status = _parameterUpdateExternalEvent.Raise();
        if (!string.Equals(status.ToString(), "Scheduled", StringComparison.OrdinalIgnoreCase))
        {
            IsBusy = false;
            CurrentOperationStatus = "Views updated in Revit model.";
        }
    }

    [RelayCommand]
    private void Apply()
    {
        if (IsBusy) return;

        // Collect checked items; fall back to the highlighted row or all staged items so Apply always acts on the user's selection
        var targets = ManagedItems.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0 && SelectedManagedItem != null)
        {
            SelectedManagedItem.IsSelected = true;
            targets.Add(SelectedManagedItem);
        }
        if (targets.Count == 0 && ManagedItems.Count > 0)
        {
            targets.AddRange(ManagedItems);
        }

        if (targets.Count == 0)
        {
            CurrentOperationStatus = "No items available. Please add or select an Excel, PDF, or Image file to apply.";
            return;
        }

        // Active document validation
        var currentDoc = RevitContext.ActiveDocument ?? _doc;
        if (currentDoc == null || !currentDoc.IsValidObject)
        {
            CurrentOperationStatus = "No active Revit document found. Open a project before applying.";
            return;
        }

        if (currentDoc.IsReadOnly)
        {
            CurrentOperationStatus = "The active Revit document is read-only. Cannot apply changes.";
            return;
        }

        _logging.LogInfo("Apply", "Command", $"Applying {targets.Count} selected item(s) to current Revit model '{currentDoc.Title}'...");
        ExecuteBatchUpdate(targets);
    }

    private static void RefreshRevitActiveView(Document? doc, ElementId? appliedViewId)
    {
        if (doc == null || !doc.IsValidObject) return;

        try
        {
            var uiDoc = RevitContext.UiApplication?.ActiveUIDocument;
            if (uiDoc == null) return;

            if (appliedViewId != null && appliedViewId != ElementId.InvalidElementId)
            {
                if (doc.GetElement(appliedViewId) is View appliedView)
                {
                    try
                    {
                        if (uiDoc.ActiveView == null || uiDoc.ActiveView.Id != appliedView.Id)
                        {
                            uiDoc.RequestViewChange(appliedView);
                        }
                    }
                    catch { }
                }
            }

            try
            {
                uiDoc.RefreshActiveView();
            }
            catch { }
        }
        catch { }
    }

    [RelayCommand]
    private void EditItem(ManagedScheduleItem? item)
    {
        var target = item ?? SelectedManagedItem;
        if (target == null) return;

        SelectedManagedItem = target;
        RelinkSelected();
    }

    [RelayCommand]
    private void Refresh()
    {
        RefreshSources();
    }

    [RelayCommand]
    private void Feedback()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "mailto:support@smartschedule.bim?subject=SmartSchedule%20Feedback",
                UseShellExecute = true
            });
        }
        catch { }
    }

    [RelayCommand]
    private void NeedHelp()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://docs.dirootsone.diroots.com/docs/pages/TableGen/TG-TableGen.html",
                UseShellExecute = true
            });
        }
        catch { }
    }

    [RelayCommand]
    private void BrowseWatermark()
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Source Files (Excel, PDF, or Image)",
            Filter = "Supported Files (*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Excel Files (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|PDF Files (*.pdf)|*.pdf|Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (ofd.ShowDialog() == true)
        {
            AddFiles(ofd.FileNames);
        }
    }

    #endregion
}