using System;
using System.Collections.Generic;
using System.Data;

namespace SmartSchedule.Models;

/// <summary>
/// Data structure holding preview rows, columns, and formatting extracted from an Excel sheet.
/// </summary>
public sealed class SpreadsheetPreviewData
{
    public string SheetName { get; set; } = string.Empty;
    public string RangeAddress { get; set; } = string.Empty;
    public List<string> ColumnNames { get; set; } = new();
    public DataTable DataTable { get; set; } = new();

    /// <summary>Snapshot used to identify actual user-edited cells.</summary>
    public DataTable? OriginalDataTable { get; set; }

    public int TotalRows { get; set; }
    public int ImportedRows => Math.Max(0, TotalRows - 1);
    public int TotalColumns { get; set; }
    public bool HasData => TotalRows > 0 && TotalColumns > 0;

    public IReadOnlyList<(int RowIndex, string ColumnName, string OriginalValue, string CurrentValue)> GetDirtyCells()
    {
        var dirty = new List<(int, string, string, string)>();
        if (OriginalDataTable == null)
            return dirty;

        int rowCount = Math.Min(DataTable.Rows.Count, OriginalDataTable.Rows.Count);
        for (int rowIndex = 0; rowIndex < rowCount; rowIndex++)
        {
            var row = DataTable.Rows[rowIndex];
            var originalRow = OriginalDataTable.Rows[rowIndex];
            foreach (DataColumn column in DataTable.Columns)
            {
                if (!OriginalDataTable.Columns.Contains(column.ColumnName)) continue;

                string current = row[column]?.ToString()?.Trim() ?? string.Empty;
                string original = originalRow[column.ColumnName]?.ToString()?.Trim() ?? string.Empty;
                if (!string.Equals(current, original, StringComparison.Ordinal))
                    dirty.Add((rowIndex, column.ColumnName, original, current));
            }
        }
        return dirty;
    }
}
