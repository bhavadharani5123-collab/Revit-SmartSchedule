using System;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using SmartSchedule.Services;
using SmartSchedule.ViewModels;
using SmartSchedule.Views;

namespace SmartSchedule.Commands;

/// <summary>
/// Main launch command for SmartSchedule.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class SmartScheduleCommand : ExternalCommand
{
    private static SmartScheduleView? _activeWindow;

    public override void Execute()
    {
        LoggingService.LogDiagnostic("Startup", "Ribbon command executed.");

        try
        {
            // Activate existing window if already open and visible
            if (_activeWindow is { IsVisible: true })
            {
                if (_activeWindow.WindowState == WindowState.Minimized)
                {
                    _activeWindow.WindowState = WindowState.Normal;
                }

                _activeWindow.Activate();
                LoggingService.LogDiagnostic("Startup", "Existing SmartSchedule window activated.");
                return;
            }

            var doc = RevitContext.ActiveDocument;

            if (doc == null)
            {
                LoggingService.LogDiagnostic("Startup", "Execution halted: No active Revit document.");
                TaskDialog.Show(
                    "SmartSchedule",
                    "Please open a Revit project before running SmartSchedule.");
                return;
            }

            LoggingService.LogDiagnostic("Startup", $"Active Revit document retrieved: {doc.Title}");

            LoggingService.LogDiagnostic("Startup", "Constructing SmartSchedule ViewModel...");
            var viewModel = new SmartScheduleViewModel(doc);
            LoggingService.LogDiagnostic("Startup", "ViewModel constructed successfully.");

            LoggingService.LogDiagnostic("Startup", "Constructing SmartSchedule WPF window...");
            var view = new SmartScheduleView(viewModel);
            _activeWindow = view;
            LoggingService.LogDiagnostic("Startup", "WPF window constructed successfully.");

            // Attach owner to Revit main window to ensure proper modal hierarchy
            var helper = new WindowInteropHelper(view)
            {
                Owner = RevitContext.UiApplication.MainWindowHandle
            };

            // Catch any unhandled dispatcher exceptions cleanly without closing Revit
            view.Dispatcher.UnhandledException += (s, args) =>
            {
                LoggingService.LogException("WPF Dispatcher", args.Exception);
                args.Handled = true;
            };

            view.Closed += (s, e) =>
            {
                _activeWindow = null;
                LoggingService.LogDiagnostic("Lifecycle", "SmartSchedule window closed.");
            };

            LoggingService.LogDiagnostic("Startup", "Displaying SmartSchedule WPF window via ShowDialog().");
            view.ShowDialog();
        }
        catch (Exception ex)
        {
            LoggingService.LogException("Startup Failure", ex);
        }
        finally
        {
            _activeWindow = null;
        }
    }
}
