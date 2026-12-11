using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SmartSchedule.Services;

/// <summary>
/// Schedulable category descriptor.
/// </summary>
public sealed class SchedulableCategoryItem
{
    public string Name { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public BuiltInCategory BuiltInCategory { get; set; } = BuiltInCategory.INVALID;
    public int ElementCount { get; set; }
    public bool IsSelected { get; set; }
    public string Group { get; set; } = "Architecture";

    public string DisplayText => ElementCount > 0 ? $"{Name} ({ElementCount})" : Name;
    public override string ToString() => DisplayText;
}

/// <summary>
/// Service to query and filter Revit categories for schedule creation.
/// </summary>
public sealed class CategoryService
{
    private static readonly (BuiltInCategory Bic, string Group)[] PriorityCategories =
    {
        (BuiltInCategory.OST_Doors, "Architecture"),
        (BuiltInCategory.OST_Windows, "Architecture"),
        (BuiltInCategory.OST_Rooms, "Architecture"),
        (BuiltInCategory.OST_Walls, "Architecture"),
        (BuiltInCategory.OST_Floors, "Architecture"),
        (BuiltInCategory.OST_Ceilings, "Architecture"),
        (BuiltInCategory.OST_Furniture, "Interiors"),
        (BuiltInCategory.OST_MechanicalEquipment, "MEP"),
        (BuiltInCategory.OST_DuctCurves, "MEP"),
        (BuiltInCategory.OST_ElectricalFixtures, "MEP"),
        (BuiltInCategory.OST_LightingFixtures, "MEP"),
        (BuiltInCategory.OST_PlumbingFixtures, "MEP"),
        (BuiltInCategory.OST_PipeCurves, "MEP"),
        (BuiltInCategory.OST_StructuralFraming, "Structure"),
        (BuiltInCategory.OST_StructuralColumns, "Structure"),
        (BuiltInCategory.OST_SpecialityEquipment, "Architecture")
    };

    /// <summary>
    /// Retrieves schedulable categories from the active Revit document.
    /// If document is null, returns standard architectural/MEP/structural categories.
    /// </summary>
    public List<SchedulableCategoryItem> GetSchedulableCategories(Document? doc)
    {
        var result = new List<SchedulableCategoryItem>();

        if (doc != null)
        {
            var categories = doc.Settings.Categories;
            foreach (var (bic, group) in PriorityCategories)
            {
                try
                {
                    var cat = categories.get_Item(bic);
                    if (cat != null && ViewSchedule.IsValidCategoryForSchedule(cat.Id))
                    {
                        int count = 0;
                        try
                        {
                            count = new FilteredElementCollector(doc)
                                .OfCategory(bic)
                                .WhereElementIsNotElementType()
                                .GetElementCount();
                        }
                        catch
                        {
                            // Some categories (like rooms) may need special handling
                            if (bic == BuiltInCategory.OST_Rooms)
                            {
                                count = new FilteredElementCollector(doc)
                                    .OfClass(typeof(SpatialElement))
                                    .WhereElementIsNotElementType()
                                    .GetElementCount();
                            }
                        }

#if REVIT2024_OR_GREATER
                        long catIdVal = cat.Id.Value;
#else
                        long catIdVal = cat.Id.IntegerValue;
#endif

                        result.Add(new SchedulableCategoryItem
                        {
                            Name = cat.Name,
                            CategoryId = catIdVal,
                            BuiltInCategory = bic,
                            ElementCount = count,
                            Group = group
                        });
                    }
                }
                catch
                {
                    // Continue with other categories
                }
            }
        }
        else
        {
            // Fallback for design-time / detached mode
            foreach (var (bic, group) in PriorityCategories)
            {
                string cleanName = bic.ToString().Replace("OST_", "");
                result.Add(new SchedulableCategoryItem
                {
                    Name = cleanName,
                    CategoryId = (long)bic,
                    BuiltInCategory = bic,
                    ElementCount = 0,
                    Group = group
                });
            }
        }

        return result.OrderBy(c => c.Group).ThenBy(c => c.Name).ToList();
    }
}
