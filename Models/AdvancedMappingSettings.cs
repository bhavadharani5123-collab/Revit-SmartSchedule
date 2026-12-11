using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SmartSchedule.Models;

/// <summary>
/// Mapping definition for an Excel border style to a Revit line style.
/// </summary>
public sealed partial class LineStyleMappingItem : ObservableObject
{
    [ObservableProperty]
    private string _excelLineStyle = string.Empty;

    [ObservableProperty]
    private string _revitLineStyle = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    public LineStyleMappingItem Clone() => new()
    {
        ExcelLineStyle = ExcelLineStyle,
        RevitLineStyle = RevitLineStyle,
        Description = Description
    };
}

/// <summary>
/// Mapping definition for an Excel text style/category to a Revit TextNoteType.
/// </summary>
public sealed partial class TextStyleMappingItem : ObservableObject
{
    [ObservableProperty]
    private string _excelTextStyle = string.Empty;

    [ObservableProperty]
    private string _revitTextType = string.Empty;

    [ObservableProperty]
    private string _fontProperties = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    public TextStyleMappingItem Clone() => new()
    {
        ExcelTextStyle = ExcelTextStyle,
        RevitTextType = RevitTextType,
        FontProperties = FontProperties,
        Description = Description
    };
}

/// <summary>
/// Styled cell information extracted from an Excel spreadsheet.
/// </summary>
public sealed class StyledCellData
{
    public string Text { get; set; } = string.Empty;
    public bool IsHeader { get; set; }
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }
    public bool IsUnderline { get; set; }
    public string FontName { get; set; } = "Arial";
    public double FontSize { get; set; } = 10.0;
    public string HorizontalAlignment { get; set; } = "Left"; // Left, Center, Right
    public string VerticalAlignment { get; set; } = "Middle"; // Top, Middle, Bottom
    public bool WrapText { get; set; }
    public string TopBorderStyle { get; set; } = "Thin";
    public string BottomBorderStyle { get; set; } = "Thin";
    public string LeftBorderStyle { get; set; } = "Thin";
    public string RightBorderStyle { get; set; } = "Thin";

    // Exact Excel dimensions converted to Revit paper space (feet)
    public double ColumnWidthFeet { get; set; }
    public double RowHeightFeet { get; set; }

    // Excel cell fill / background color
    public bool HasBackgroundColor { get; set; }
    public byte BgR { get; set; } = 255;
    public byte BgG { get; set; } = 255;
    public byte BgB { get; set; } = 255;

    // Excel font color
    public bool HasFontColor { get; set; }
    public byte FgR { get; set; }
    public byte FgG { get; set; }
    public byte FgB { get; set; }

    // Merged cell span (relative to target range)
    public bool IsMerged { get; set; }
    public bool IsMergeOrigin { get; set; }
    public int MergeRowSpan { get; set; } = 1;
    public int MergeColSpan { get; set; } = 1;
}

/// <summary>
/// Configuration preferences for Advanced Excel-to-Revit mapping.
/// Supports General, Line Style, and Text Style functional tabs.
/// </summary>
public sealed partial class AdvancedMappingSettings : ObservableObject
{
    #region General Tab: Advanced Mapping Toggle

    [ObservableProperty]
    private bool _useAdvancedMapping = false;

    #endregion

    #region General Tab: Update Behavior

    [ObservableProperty]
    private string _updateBehavior = "Preserve existing Revit formatting where possible";

    #endregion

    #region General Tab: Units and Formatting

    [ObservableProperty]
    private string _numericFormatHandling = "As Displayed in Excel";

    [ObservableProperty]
    private bool _preserveNumberFormatting = true;

    [ObservableProperty]
    private string _emptyCellHandling = "Leave Blank";

    [ObservableProperty]
    private bool _preserveTextWrapping = true;

    [ObservableProperty]
    private bool _preserveHorizontalAlignment = true;

    #endregion

    #region Line Style Tab

    [ObservableProperty]
    private List<LineStyleMappingItem> _lineStyleMappings = new();

    #endregion

    #region Text Style Tab

    [ObservableProperty]
    private List<TextStyleMappingItem> _textStyleMappings = new();

    #endregion

    /// <summary>
    /// Creates a deep clone of the settings for safe editing in dialogs.
    /// </summary>
    public AdvancedMappingSettings Clone()
    {
        var clone = new AdvancedMappingSettings
        {
            UseAdvancedMapping = UseAdvancedMapping,
            UpdateBehavior = UpdateBehavior,
            NumericFormatHandling = NumericFormatHandling,
            PreserveNumberFormatting = PreserveNumberFormatting,
            EmptyCellHandling = EmptyCellHandling,
            PreserveTextWrapping = PreserveTextWrapping,
            PreserveHorizontalAlignment = PreserveHorizontalAlignment,
            LineStyleMappings = LineStyleMappings.Select(l => l.Clone()).ToList(),
            TextStyleMappings = TextStyleMappings.Select(t => t.Clone()).ToList()
        };
        return clone;
    }

    /// <summary>
    /// Populates safe defaults if mappings are empty or missing entries.
    /// </summary>
    public void EnsureDefaults()
    {
        if (LineStyleMappings == null || LineStyleMappings.Count == 0)
        {
            LineStyleMappings = CreateDefaultLineMappings();
        }
        else
        {
            var existingKeys = LineStyleMappings.Select(l => l.ExcelLineStyle).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var def in CreateDefaultLineMappings())
            {
                if (!existingKeys.Contains(def.ExcelLineStyle))
                {
                    LineStyleMappings.Add(def);
                }
            }
        }

        if (TextStyleMappings == null || TextStyleMappings.Count == 0)
        {
            TextStyleMappings = CreateDefaultTextMappings();
        }
        else
        {
            var existingKeys = TextStyleMappings.Select(t => t.ExcelTextStyle).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var def in CreateDefaultTextMappings())
            {
                if (!existingKeys.Contains(def.ExcelTextStyle))
                {
                    TextStyleMappings.Add(def);
                }
            }
        }
    }

    public static List<LineStyleMappingItem> CreateDefaultLineMappings() => new()
    {
        new LineStyleMappingItem
        {
            ExcelLineStyle = "None",
            RevitLineStyle = "[None / Do Not Draw]",
            Description = "No border line drawn in Revit view"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Thin / Solid",
            RevitLineStyle = "<Thin Lines>",
            Description = "Standard cell gridlines and interior borders"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Medium",
            RevitLineStyle = "<Medium Lines>",
            Description = "Column headers and section divider borders"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Thick",
            RevitLineStyle = "<Wide Lines>",
            Description = "Table outer boundary and prominent emphasis borders"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Dashed",
            RevitLineStyle = "<Hidden Lines>",
            Description = "Dashed grid lines"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Dotted",
            RevitLineStyle = "<Demolished>",
            Description = "Dotted line pattern borders"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Dash-Dot",
            RevitLineStyle = "<Overhead>",
            Description = "Alternating dash-dot border lines"
        },
        new LineStyleMappingItem
        {
            ExcelLineStyle = "Double",
            RevitLineStyle = "<Wide Lines>",
            Description = "Double-line borders (rendered as emphasized wide lines)"
        }
    };

    public static List<TextStyleMappingItem> CreateDefaultTextMappings() => new()
    {
        new TextStyleMappingItem
        {
            ExcelTextStyle = "Header Cells (Row 1)",
            RevitTextType = "<Default Project TextType>",
            FontProperties = "Bold: Yes, Size: 3.5mm / 1/8\"",
            Description = "Column title and table header row text"
        },
        new TextStyleMappingItem
        {
            ExcelTextStyle = "Standard Data Cells",
            RevitTextType = "<Default Project TextType>",
            FontProperties = "Regular, Size: 2.5mm / 3/32\"",
            Description = "General numeric and text cell content"
        },
        new TextStyleMappingItem
        {
            ExcelTextStyle = "Bold Formatted Cells",
            RevitTextType = "<Default Project TextType>",
            FontProperties = "Bold: Yes, Emphasis style",
            Description = "Cells with explicit bold formatting in Excel"
        },
        new TextStyleMappingItem
        {
            ExcelTextStyle = "Italic Formatted Cells",
            RevitTextType = "<Default Project TextType>",
            FontProperties = "Italic: Yes, Notes and annotations",
            Description = "Cells with italicized formatting in Excel"
        },
        new TextStyleMappingItem
        {
            ExcelTextStyle = "Title / Summary Cells",
            RevitTextType = "<Default Project TextType>",
            FontProperties = "Large, Bold: Yes, Size: 5.0mm / 1/4\"",
            Description = "Worksheet title block and table summary totals"
        }
    };

    public static AdvancedMappingSettings CreateDefault()
    {
        var settings = new AdvancedMappingSettings();
        settings.EnsureDefaults();
        return settings;
    }

    #region Persistence

    public static string GetSettingsFilePath()
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SmartSchedule");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "advanced_mapping_settings.json");
    }

    public static AdvancedMappingSettings Load()
    {
        try
        {
            string path = GetSettingsFilePath();
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AdvancedMappingSettings>(json);
                if (loaded != null)
                {
                    loaded.EnsureDefaults();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load AdvancedMappingSettings: {ex.Message}");
        }

        return CreateDefault();
    }

    public void Save()
    {
        try
        {
            string path = GetSettingsFilePath();
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save AdvancedMappingSettings: {ex.Message}");
        }
    }

    #endregion
}
