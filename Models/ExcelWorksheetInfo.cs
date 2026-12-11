using System.Collections.Generic;

namespace SmartSchedule.Models;

/// <summary>
/// Information about a single worksheet in an Excel workbook.
/// </summary>
public sealed class ExcelWorksheetInfo
{
    public string SheetName { get; set; } = string.Empty;
    public int SheetIndex { get; set; }
    public int RowCount { get; set; }
    public int ColumnCount { get; set; }
    public bool HasData { get; set; }
    public string UsedRangeAddress { get; set; } = "A1:Z50";
    public string PrintAreaAddress { get; set; } = string.Empty;
    public List<string> NamedRanges { get; set; } = new();

    public override string ToString() => SheetName;
}
