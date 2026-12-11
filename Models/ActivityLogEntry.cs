using System;

namespace SmartSchedule.Models;

/// <summary>
/// Status of an activity or operation log.
/// </summary>
public enum ActivityResult
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Log item for user activity feed and audit trail.
/// </summary>
public sealed class ActivityLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string SourceName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public ActivityResult Result { get; set; } = ActivityResult.Info;
    public string Message { get; set; } = string.Empty;

    public string ResultBadgeColor => Result switch
    {
        ActivityResult.Success => "#10B981",
        ActivityResult.Warning => "#F59E0B",
        ActivityResult.Error => "#EF4444",
        _ => "#0284C7"
    };

    public string FormattedTime => Timestamp.ToString("HH:mm:ss");
}
