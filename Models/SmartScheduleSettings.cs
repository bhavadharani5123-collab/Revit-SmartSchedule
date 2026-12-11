namespace SmartSchedule.Models;

/// <summary>
/// Application settings and defaults.
/// </summary>
public sealed class SmartScheduleSettings
{
    public string DefaultImportMode { get; set; } = "Table";
    public string DefaultOutputMode { get; set; } = "Schedule View";
    public string DefaultUpdateBehavior { get; set; } = "Update Data (Preserve Formatting)";
    public string DefaultNumericFormat { get; set; } = "System Regional Settings";
    public bool DefaultBlackAndWhite { get; set; } = false;
    public int DefaultDpi { get; set; } = 300;
    public bool ConfirmDestructiveActions { get; set; } = true;
    public bool AutoCheckForUpdatesOnOpen { get; set; } = true;
    public bool EnableDiagnosticLogging { get; set; } = true;
}
