using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Service to inspect, query, and map Revit parameters for schedules and categories.
/// </summary>
public sealed class ParameterService
{
    /// <summary>
    /// Gets all schedulable parameters for a given category in the Revit document.
    /// </summary>
    public List<ParameterInfo> GetParametersForCategory(Document? doc, BuiltInCategory bic)
    {
        var parameters = new Dictionary<string, ParameterInfo>(StringComparer.OrdinalIgnoreCase);

        if (doc != null && bic != BuiltInCategory.INVALID)
        {
            try
            {
                // Sample up to 5 elements to extract parameters
                var sampleElements = new FilteredElementCollector(doc)
                    .OfCategory(bic)
                    .WhereElementIsNotElementType()
                    .Take(5)
                    .ToList();

                foreach (var elem in sampleElements)
                {
                    // Instance parameters
                    foreach (Parameter p in elem.Parameters)
                    {
                        if (p.Definition == null || string.IsNullOrWhiteSpace(p.Definition.Name))
                            continue;

                        string name = p.Definition.Name;
                        if (!parameters.ContainsKey(name))
                        {
                            parameters[name] = CreateParameterInfo(p, elem, isType: false);
                        }
                    }

                    // Type parameters
                    var typeId = elem.GetTypeId();
                    if (typeId != null && typeId != ElementId.InvalidElementId)
                    {
                        var elemType = doc.GetElement(typeId);
                        if (elemType != null)
                        {
                            foreach (Parameter p in elemType.Parameters)
                            {
                                if (p.Definition == null || string.IsNullOrWhiteSpace(p.Definition.Name))
                                    continue;

                                string name = p.Definition.Name;
                                if (!parameters.ContainsKey(name))
                                {
                                    parameters[name] = CreateParameterInfo(p, elemType, isType: true);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to query parameters for category {bic}: {ex.Message}");
            }
        }

        // If no elements exist or parameters empty, provide standard common BIM parameters
        if (parameters.Count == 0)
        {
            AddFallbackParameters(parameters);
        }

        return parameters.Values.OrderBy(p => p.DisplayName).ToList();
    }

    private ParameterInfo CreateParameterInfo(Parameter p, Element elem, bool isType)
    {
        string sampleVal = string.Empty;
        try
        {
            sampleVal = p.AsValueString() ?? p.AsString() ?? string.Empty;
            if (string.IsNullOrEmpty(sampleVal) && p.StorageType == StorageType.Integer)
            {
                sampleVal = p.AsInteger().ToString();
            }
            else if (string.IsNullOrEmpty(sampleVal) && p.StorageType == StorageType.Double)
            {
                sampleVal = p.AsDouble().ToString("F2");
            }
        }
        catch
        {
            // Ignore value formatting failures
        }

        bool isBuiltIn = false;
        try
        {
            if (p.Definition is InternalDefinition id)
            {
                isBuiltIn = id.BuiltInParameter != BuiltInParameter.INVALID;
            }
        }
        catch { }

        string storageStr = p.StorageType switch
        {
            StorageType.String => "Text",
            StorageType.Integer => "Integer",
            StorageType.Double => "Length/Number",
            StorageType.ElementId => "Element ID",
            _ => "None"
        };

        return new ParameterInfo
        {
            Name = p.Definition.Name,
            DisplayName = isType ? $"{p.Definition.Name} (Type)" : p.Definition.Name,
            ParameterId = p.Id.ToString(),
            StorageType = storageStr,
            IsReadOnly = p.IsReadOnly,
            IsBuiltIn = isBuiltIn,
            IsShared = p.IsShared,
            SampleValue = sampleVal
        };
    }

    private void AddFallbackParameters(Dictionary<string, ParameterInfo> dict)
    {
        var defaults = new[]
        {
            ("Mark", "Text", false, "D-001"),
            ("Type Name", "Text", true, "Single-Flush 900x2100"),
            ("Family and Type", "Text", true, "Door : Single-Flush"),
            ("Family", "Text", true, "Door"),
            ("Width", "Length/Number", false, "900 mm"),
            ("Height", "Length/Number", false, "2100 mm"),
            ("Level", "Text", true, "Level 1"),
            ("Comments", "Text", false, "Fire rated"),
            ("Cost", "Length/Number", false, "250.00"),
            ("Description", "Text", false, "Standard timber door"),
            ("Manufacturer", "Text", false, "Generic"),
            ("Model", "Text", false, "MDL-2026")
        };

        foreach (var (name, storage, readOnly, sample) in defaults)
        {
            dict[name] = new ParameterInfo
            {
                Name = name,
                DisplayName = name,
                StorageType = storage,
                IsReadOnly = readOnly,
                SampleValue = sample
            };
        }
    }

    /// <summary>
    /// Generates intelligent parameter mappings between Excel columns and Revit parameters.
    /// </summary>
    public List<ParameterMappingItem> AutoMapColumns(IEnumerable<string> excelColumns, IEnumerable<ParameterInfo> availableParams)
    {
        var result = new List<ParameterMappingItem>();
        var paramList = availableParams.ToList();

        foreach (var col in excelColumns)
        {
            var cleanCol = col.Trim();

            // Try exact match
            var match = paramList.FirstOrDefault(p => string.Equals(p.Name, cleanCol, StringComparison.OrdinalIgnoreCase))
                     ?? paramList.FirstOrDefault(p => p.DisplayName.StartsWith(cleanCol, StringComparison.OrdinalIgnoreCase))
                     ?? paramList.FirstOrDefault(p => cleanCol.IndexOf(p.Name, StringComparison.OrdinalIgnoreCase) >= 0);

            if (match != null)
            {
                result.Add(new ParameterMappingItem
                {
                    SourceColumn = cleanCol,
                    DestinationParameter = match.Name,
                    StorageType = match.StorageType,
                    IsMapped = true,
                    IsReadOnly = match.IsReadOnly,
                    MappingStatus = match.IsReadOnly ? "Read-Only" : "Valid",
                    ValidationMessage = match.IsReadOnly ? "Parameter is read-only; will display but cannot be updated." : "Ready to map",
                    SampleValue = match.SampleValue
                });
            }
            else
            {
                result.Add(new ParameterMappingItem
                {
                    SourceColumn = cleanCol,
                    DestinationParameter = "<Unmapped>",
                    StorageType = "Text",
                    IsMapped = false,
                    IsReadOnly = false,
                    MappingStatus = "Unmapped",
                    ValidationMessage = "No automatic matching Revit parameter found.",
                    SampleValue = string.Empty
                });
            }
        }

        return result;
    }
}
