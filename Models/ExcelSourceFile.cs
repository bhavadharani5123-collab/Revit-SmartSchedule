using System;
using System.Collections.Generic;

namespace SmartSchedule.Models;

/// <summary>
/// Represents an imported Excel spreadsheet source file.
/// </summary>
public sealed class ExcelSourceFile
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FileExtension { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTime LastModified { get; set; }
    public int WorksheetCount { get; set; }
    public List<ExcelWorksheetInfo> Worksheets { get; set; } = new();
    public bool IsValid { get; set; } = true;
    public string ValidationMessage { get; set; } = "Valid";
    public string Status { get; set; } = "Loaded";

    public string FormattedFileSize
    {
        get
        {
            if (FileSizeBytes < 1024) return $"{FileSizeBytes} B";
            if (FileSizeBytes < 1024 * 1024) return $"{FileSizeBytes / 1024.0:F1} KB";
            return $"{FileSizeBytes / (1024.0 * 1024.0):F2} MB";
        }
    }
}
