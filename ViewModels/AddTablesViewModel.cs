using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartSchedule.Models;
using SmartSchedule.Services;

namespace SmartSchedule.ViewModels;

/// <summary>
/// ViewModel controlling the Add Tables dialog.
/// </summary>
public sealed partial class AddTablesViewModel : ObservableObject
{
    private readonly Document? _doc;
    private readonly ExcelReaderService _excelReader;
    private readonly ScheduleService _scheduleService;
    private readonly TableGraphicsService _tableGraphics;
    private readonly LoggingService _logging;

    [ObservableProperty]
    private int _numberOfCopies = 1;

    [ObservableProperty]
    private string _filePath = string.Empty;

    public ObservableCollection<string> AvailableWorksheets { get; } = new();

    [ObservableProperty]
    private string? _selectedWorksheet;

    public ObservableCollection<string> AvailableRegions { get; } = new();

    [ObservableProperty]
    private string _selectedRegion = "<Used Range>";

    public List<string> AvailableViewTypes { get; } = new()
    {
        "Schedule View",
        "Drafting View",
        "Legend View"
    };

    [ObservableProperty]
    private string _selectedViewType = "Schedule View";

    [ObservableProperty]
    private double _viewScale = 1.0;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    public List<ManagedScheduleItem> CreatedItems { get; } = new();

    public event EventHandler<bool>? RequestClose;

    public AddTablesViewModel(
        Document? doc,
        ExcelReaderService excelReader,
        ScheduleService scheduleService,
        TableGraphicsService tableGraphics,
        LoggingService logging)
    {
        _doc = doc;
        _excelReader = excelReader;
        _scheduleService = scheduleService;
        _tableGraphics = tableGraphics;
        _logging = logging;
    }

    [RelayCommand]
    private void BrowseFile()
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Source File (Excel, PDF, or Image)",
            Filter = "Supported Files (*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.xlsx;*.xlsm;*.csv;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|Excel Files (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|PDF Files (*.pdf)|*.pdf|Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All Files (*.*)|*.*",
            Multiselect = false
        };

        if (ofd.ShowDialog() == true)
        {
            LoadWorkbook(ofd.FileName);
        }
    }

    public void LoadWorkbook(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetError("Selected file does not exist or is inaccessible.");
            return;
        }

        try
        {
            FilePath = path;
            ClearError();

            if (ExcelReaderService.IsPdfFile(path) || ExcelReaderService.IsImageFile(path))
            {
                SelectedViewType = "Drafting View";
            }
            else if (ExcelReaderService.IsExcelFile(path))
            {
                SelectedViewType = "Schedule View";
            }

            var inspected = _excelReader.InspectFile(path);
            AvailableWorksheets.Clear();

            foreach (var ws in inspected.Worksheets)
            {
                AvailableWorksheets.Add(ws.SheetName);
            }

            if (AvailableWorksheets.Count > 0)
            {
                SelectedWorksheet = AvailableWorksheets[0];
            }
            else
            {
                SelectedWorksheet = null;
                SetError("The selected file contains no readable sheets or pages.");
            }
        }
        catch (Exception ex)
        {
            SetError($"Error reading file: {ex.Message}");
            _logging.LogError("AddTables", "InspectFile", ex.Message);
        }
    }

    partial void OnSelectedWorksheetChanged(string? value)
    {
        AvailableRegions.Clear();

        bool isPdf = ExcelReaderService.IsPdfFile(FilePath);
        bool isImage = ExcelReaderService.IsImageFile(FilePath);

        if (!isPdf && !isImage)
        {
            AvailableRegions.Add("<Used Range>");
        }

        if (!string.IsNullOrEmpty(FilePath) && !string.IsNullOrEmpty(value) && File.Exists(FilePath))
        {
            try
            {
                var inspected = _excelReader.InspectFile(FilePath);
                var sheet = inspected.Worksheets.FirstOrDefault(w => string.Equals(w.SheetName, value, StringComparison.OrdinalIgnoreCase));
                if (sheet != null)
                {
                    foreach (var nr in sheet.NamedRanges)
                    {
                        if (!string.IsNullOrWhiteSpace(nr) && !AvailableRegions.Contains(nr))
                        {
                            AvailableRegions.Add(nr);
                        }
                    }
                }
            }
            catch { }
        }

        if (AvailableRegions.Count == 0)
        {
            AvailableRegions.Add("<Used Range>");
        }

        SelectedRegion = AvailableRegions[0];
    }

    [RelayCommand]
    private void Ok()
    {
        if (string.IsNullOrWhiteSpace(FilePath) || !File.Exists(FilePath))
        {
            SetError("Please browse and select a valid Excel, PDF, or Image file.");
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedWorksheet))
        {
            SetError("Please select a worksheet or page source.");
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedViewType) || !AvailableViewTypes.Contains(SelectedViewType))
        {
            SetError("Please select a valid View Type (Drafting View, Schedule View, or Legend View).");
            return;
        }

        if (NumberOfCopies < 1 || NumberOfCopies > 50)
        {
            SetError("Number of copies must be between 1 and 50.");
            return;
        }

        if (ViewScale <= 0)
        {
            SetError("View scale must be greater than 0.");
            return;
        }

        ClearError();
        CreatedItems.Clear();

        try
        {
            var fileName = Path.GetFileName(FilePath);
            var baseFileName = Path.GetFileNameWithoutExtension(FilePath);
            var settings = AdvancedMappingSettings.Load();

            bool isPdf = ExcelReaderService.IsPdfFile(FilePath);
            bool isImage = ExcelReaderService.IsImageFile(FilePath);
            bool isExcel = ExcelReaderService.IsExcelFile(FilePath);

            List<List<string>> matrix = new();
            List<List<StyledCellData>> styledMatrix = new();

            if (isExcel)
            {
                (matrix, styledMatrix) = _excelReader.ReadStyledCellMatrix(FilePath, SelectedWorksheet!, SelectedRegion, settings);
            }

            for (int copy = 1; copy <= NumberOfCopies; copy++)
            {
                long viewId = -1;
                string uniqueId = string.Empty;
                string statusMsg = "Created successfully";
                string actualViewType = SelectedViewType;
                string namePrefix = (isPdf || isImage)
                    ? baseFileName
                    : (string.Equals(SelectedWorksheet, "Sheet1", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(baseFileName)
                        ? baseFileName
                        : SelectedWorksheet!);
                string targetName;

                if (_doc != null)
                {
                    if (isPdf || isImage)
                    {
                        targetName = NumberOfCopies == 1
                            ? $"{namePrefix} {SelectedViewType.Replace(" View", "")}"
                            : $"{namePrefix} {SelectedViewType.Replace(" View", "")} ({copy})";

                        var (imgSuccess, imgMsg, imgView) = _tableGraphics.CreateOrUpdateImageView(
                            _doc,
                            targetName,
                            SelectedViewType,
                            FilePath,
                            SelectedRegion,
                            dpi: 300,
                            blackAndWhite: false,
                            scale: ViewScale);

                        if (!imgSuccess || imgView == null)
                        {
                            SetError(imgMsg);
                            return;
                        }

#if REVIT2024_OR_GREATER
                        viewId = imgView.Id.Value;
#else
                        viewId = imgView.Id.IntegerValue;
#endif
                        uniqueId = imgView.UniqueId;
                        targetName = imgView.Name;
                        statusMsg = imgMsg;
                        actualViewType = imgView is ViewSchedule
                            ? "Schedule View"
                            : (imgView.ViewType == ViewType.Legend ? "Legend View" : "Drafting View");
                    }
                    else if (SelectedViewType == "Schedule View")
                    {
                        targetName = NumberOfCopies == 1
                            ? $"{namePrefix} Schedule"
                            : $"{namePrefix} Schedule ({copy})";

                        var config = new ScheduleConfiguration
                        {
                            ScheduleName = targetName,
                            SourceFilePath = FilePath,
                            WorksheetName = SelectedWorksheet ?? string.Empty,
                            RangeSelection = SelectedRegion,
                            ViewType = "Schedule View",
                            ViewScale = ViewScale,
                            UseAdvancedMapping = settings.UseAdvancedMapping,
                            IsTableGenManaged = false
                        };

                        var (success, msg, schedule) = _scheduleService.CreateNativeSchedule(_doc, config, matrix, styledMatrix);
                        if (!success || schedule == null)
                        {
                            SetError($"Failed to create Schedule View: {msg}");
                            return;
                        }

#if REVIT2024_OR_GREATER
                        viewId = schedule.Id.Value;
#else
                        viewId = schedule.Id.IntegerValue;
#endif
                        uniqueId = schedule.UniqueId;
                        targetName = schedule.Name;
                        statusMsg = msg;
                        actualViewType = "Schedule View";
                    }
                    else if (SelectedViewType == "Legend View")
                    {
                        targetName = NumberOfCopies == 1
                            ? $"{namePrefix} Legend"
                            : $"{namePrefix} Legend ({copy})";

                        var (success, msg, legendView) = _tableGraphics.CreateTableLegendView(
                            _doc, targetName, matrix, scale: ViewScale, settings: settings, styledMatrix: styledMatrix);
                        if (!success || legendView == null)
                        {
                            SetError(msg);
                            return;
                        }

#if REVIT2024_OR_GREATER
                        viewId = legendView.Id.Value;
#else
                        viewId = legendView.Id.IntegerValue;
#endif
                        uniqueId = legendView.UniqueId;
                        targetName = legendView.Name;
                        statusMsg = msg;
                        actualViewType = "Legend View";
                    }
                    else // Drafting View
                    {
                        targetName = NumberOfCopies == 1
                            ? $"{namePrefix} Drafting"
                            : $"{namePrefix} Drafting ({copy})";

                        var (success, msg, draftingView) = _tableGraphics.CreateTableDraftingView(
                            _doc, targetName, matrix, scale: ViewScale, settings: settings, styledMatrix: styledMatrix);
                        if (!success || draftingView == null)
                        {
                            SetError(msg);
                            return;
                        }

#if REVIT2024_OR_GREATER
                        viewId = draftingView.Id.Value;
#else
                        viewId = draftingView.Id.IntegerValue;
#endif
                        uniqueId = draftingView.UniqueId;
                        targetName = draftingView.Name;
                        statusMsg = msg;
                        actualViewType = "Drafting View";
                    }
                }
                else
                {
                    targetName = SelectedViewType switch
                    {
                        "Schedule View" => NumberOfCopies == 1 ? $"{namePrefix} Schedule" : $"{namePrefix} Schedule ({copy})",
                        "Legend View" => NumberOfCopies == 1 ? $"{namePrefix} Legend" : $"{namePrefix} Legend ({copy})",
                        _ => NumberOfCopies == 1 ? $"{namePrefix} Drafting" : $"{namePrefix} Drafting ({copy})"
                    };
                    statusMsg = $"Created {SelectedViewType} (simulation).";
                    actualViewType = SelectedViewType;
                }

                var item = new ManagedScheduleItem
                {
                    IsSelected = true,
                    ViewName = targetName,
                    FilePath = FilePath,
                    FileName = fileName,
                    SourceType = ExcelReaderService.GetSourceType(FilePath),
                    ScheduleType = (isPdf || isImage) ? "Image" : "Table",
                    WorksheetName = SelectedWorksheet ?? string.Empty,
                    RangeSelection = SelectedRegion,
                    PageSelection = isPdf ? SelectedRegion : "All Pages",
                    ViewType = actualViewType,
                    ViewScale = ViewScale,
                    Status = SyncStatus.Updated,
                    StatusMessage = statusMsg,
                    LastModified = File.GetLastWriteTime(FilePath),
                    LastSynchronized = DateTime.Now,
                    RevitViewId = viewId,
                    RevitUniqueId = uniqueId,
                    DocumentTitle = _doc?.Title ?? string.Empty,
                    DocumentPath = _doc?.PathName ?? string.Empty,
                    AutoSync = false,
                    UseAdvancedMapping = settings.UseAdvancedMapping,
                    IsTableGenManaged = false
                };

                CreatedItems.Add(item);
            }

            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            SetError($"Failed to create view: {ex.Message}");
            _logging.LogError("AddTables", "Create", ex.Message);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestClose?.Invoke(this, false);
    }

    [RelayCommand]
    private void OpenHelp()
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

    private void SetError(string msg)
    {
        ErrorMessage = msg;
        HasError = true;
    }

    private void ClearError()
    {
        ErrorMessage = string.Empty;
        HasError = false;
    }
}
