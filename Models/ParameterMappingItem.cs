using CommunityToolkit.Mvvm.ComponentModel;

namespace SmartSchedule.Models;

/// <summary>
/// Mapping row between an Excel column and a Revit parameter.
/// </summary>
public sealed partial class ParameterMappingItem : ObservableObject
{
    [ObservableProperty]
    private string _sourceColumn = string.Empty;

    [ObservableProperty]
    private string _destinationParameter = string.Empty;

    [ObservableProperty]
    private string _storageType = "Text";

    [ObservableProperty]
    private bool _isMapped = true;

    [ObservableProperty]
    private bool _isReadOnly = false;

    [ObservableProperty]
    private string _mappingStatus = "Valid";

    [ObservableProperty]
    private string _validationMessage = "Ready";

    [ObservableProperty]
    private string _sampleValue = string.Empty;
}
