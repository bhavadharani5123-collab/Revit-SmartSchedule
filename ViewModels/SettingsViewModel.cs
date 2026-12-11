using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartSchedule.Models;

namespace SmartSchedule.ViewModels;

/// <summary>
/// ViewModel governing the SmartSchedule Settings window with three functional tabs:
/// 1. General (Advanced Mapping toggle, Update Behavior, Units & Formatting)
/// 2. Line Style (Excel-to-Revit border line style mapping)
/// 3. Text Style (Excel-to-Revit text note type mapping)
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly Document? _doc;

    [ObservableProperty]
    private AdvancedMappingSettings _settings;

    [ObservableProperty]
    private int _selectedTabIndex = 0;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public ObservableCollection<string> AvailableRevitLineStyles { get; } = new();
    public ObservableCollection<string> AvailableRevitTextTypes { get; } = new();

    public ObservableCollection<string> UpdateBehaviorOptions { get; } = new()
    {
        "Preserve existing Revit formatting where possible",
        "Update imported content and apply configured mapping styles",
        "Legacy update behavior"
    };

    public ObservableCollection<string> NumericFormatOptions { get; } = new()
    {
        "As Displayed in Excel",
        "Preserve Excel Number Formatting",
        "Raw Unformatted Values"
    };

    public ObservableCollection<string> EmptyCellOptions { get; } = new()
    {
        "Leave Blank",
        "Display Hyphen (-)",
        "Display 'N/A'",
        "Display Zero (0)"
    };

    /// <summary>
    /// Event or action invoked when the window should close.
    /// Parameter indicates whether changes were saved (true) or canceled (false).
    /// </summary>
    public Action<bool>? RequestClose { get; set; }

    public SettingsViewModel(Document? doc = null)
    {
        _doc = doc;

        // Load persisted settings and clone for isolated editing (Cancel discards changes)
        var persisted = AdvancedMappingSettings.Load();
        _settings = persisted.Clone();

        LoadRevitLineStyles();
        LoadRevitTextTypes();
    }

    private void LoadRevitLineStyles()
    {
        AvailableRevitLineStyles.Clear();
        AvailableRevitLineStyles.Add("[None / Do Not Draw]");

        var stylesFound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_doc != null)
        {
            try
            {
                var linesCategory = _doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                if (linesCategory != null)
                {
                    foreach (Category subCat in linesCategory.SubCategories)
                    {
                        if (!string.IsNullOrWhiteSpace(subCat.Name))
                        {
                            stylesFound.Add(subCat.Name);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to query Revit line styles: {ex.Message}");
            }
        }

        // Standard line styles to ensure availability
        var commonStyles = new[]
        {
            "<Thin Lines>",
            "<Medium Lines>",
            "<Wide Lines>",
            "<Hidden Lines>",
            "<Overhead>",
            "<Demolished>",
            "<Beyond>",
            "<Centerline>"
        };

        foreach (var cs in commonStyles)
        {
            stylesFound.Add(cs);
        }

        foreach (var s in stylesFound.OrderBy(x => x.StartsWith("<") ? 0 : 1).ThenBy(x => x))
        {
            AvailableRevitLineStyles.Add(s);
        }
    }

    private void LoadRevitTextTypes()
    {
        AvailableRevitTextTypes.Clear();
        AvailableRevitTextTypes.Add("<Default Project TextType>");

        var typesFound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_doc != null)
        {
            try
            {
                var textTypes = new FilteredElementCollector(_doc)
                    .OfClass(typeof(TextNoteType))
                    .Cast<TextNoteType>();

                foreach (var tt in textTypes)
                {
                    if (!string.IsNullOrWhiteSpace(tt.Name))
                    {
                        typesFound.Add(tt.Name);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to query Revit TextNoteTypes: {ex.Message}");
            }
        }

        var commonText = new[]
        {
            "3/32\" Arial",
            "1/8\" Arial",
            "1/4\" Arial",
            "2.5mm Arial",
            "3.5mm Arial",
            "5.0mm Arial",
            "Schedule Header",
            "Schedule Body"
        };

        foreach (var ct in commonText)
        {
            typesFound.Add(ct);
        }

        foreach (var t in typesFound.OrderBy(x => x))
        {
            AvailableRevitTextTypes.Add(t);
        }
    }

    [RelayCommand]
    private void Save()
    {
        try
        {
            // Validate mapping entries
            Settings.EnsureDefaults();
            Settings.Save();
            StatusMessage = "Settings saved successfully.";
            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to save settings: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        // Discard any in-flight changes
        RequestClose?.Invoke(false);
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        Settings = AdvancedMappingSettings.CreateDefault();
        StatusMessage = "Settings reset to defaults (click Save to persist).";
    }
}
