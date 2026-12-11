using System;
using System.Collections.ObjectModel;
using System.IO;
using SmartSchedule.Models;

namespace SmartSchedule.Services;

/// <summary>
/// Service to record user-facing activity logs and technical diagnostics.
/// Writes to %LOCALAPPDATA%\SmartSchedule\Logs\SmartSchedule_yyyyMMdd.log.
/// </summary>
public sealed class LoggingService
{
    public static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SmartSchedule",
        "Logs");

    public ObservableCollection<ActivityLogEntry> ActivityLog { get; } = new();

    public void Log(string source, string action, ActivityResult result, string message)
    {
        var entry = new ActivityLogEntry
        {
            Timestamp = DateTime.Now,
            SourceName = source,
            Action = action,
            Result = result,
            Message = message
        };

        // UI Activity log holds most recent 50 entries
        ActivityLog.Insert(0, entry);
        while (ActivityLog.Count > 50)
        {
            ActivityLog.RemoveAt(ActivityLog.Count - 1);
        }

        LogDiagnostic(source, $"{action}: {message}");
    }

    public static void LogDiagnostic(string stage, string message, Exception? ex = null)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            string logFile = Path.Combine(LogDirectory, $"SmartSchedule_{DateTime.Now:yyyyMMdd}.log");

            string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            string line = $"[{time}] [STAGE: {stage}] {message}{Environment.NewLine}";

            if (ex != null)
            {
                line += $"[{time}] [EXCEPTION TYPE]: {ex.GetType().FullName}{Environment.NewLine}" +
                        $"[{time}] [EXCEPTION MESSAGE]: {ex.Message}{Environment.NewLine}" +
                        $"[{time}] [STACK TRACE]:{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}";

                if (ex.InnerException != null)
                {
                    line += $"[{time}] [INNER EXCEPTION]: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}{Environment.NewLine}" +
                            $"[{time}] [INNER STACK TRACE]:{Environment.NewLine}{ex.InnerException.StackTrace}{Environment.NewLine}";
                }
            }

            File.AppendAllText(logFile, line);
        }
        catch
        {
            // Silently ignore log write failures to avoid disturbing application execution
        }
    }

    public static void LogException(string stage, Exception ex)
    {
        LogDiagnostic(stage, $"Exception occurred: {ex.Message}", ex);
    }

    public void LogInfo(string source, string action, string message) => Log(source, action, ActivityResult.Info, message);
    public void LogSuccess(string source, string action, string message) => Log(source, action, ActivityResult.Success, message);
    public void LogWarning(string source, string action, string message) => Log(source, action, ActivityResult.Warning, message);
    public void LogError(string source, string action, string message) => Log(source, action, ActivityResult.Error, message);
}
