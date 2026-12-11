using System;

namespace SmartSchedule.Models;

/// <summary>
/// Represents metadata about a Revit parameter for schedule mapping and field selection.
/// </summary>
public sealed class ParameterInfo
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ParameterId { get; set; } = string.Empty;
    public string StorageType { get; set; } = "Text";
    public bool IsReadOnly { get; set; }
    public bool IsShared { get; set; }
    public bool IsBuiltIn { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string SampleValue { get; set; } = string.Empty;

    public override string ToString() => DisplayName;
}
