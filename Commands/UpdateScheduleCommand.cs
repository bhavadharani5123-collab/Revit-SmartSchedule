using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using SmartSchedule.Services;
using SmartSchedule.ViewModels;
using SmartSchedule.Views;

namespace SmartSchedule.Commands;

/// <summary>
/// Direct command to launch the Manage &amp; Sync dashboard.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class UpdateScheduleCommand : ExternalCommand
{
    public override void Execute()
    {
        try
        {
            var doc = RevitContext.ActiveDocument;

            if (doc == null)
            {
                TaskDialog.Show("SmartSchedule", "Please open a Revit project before updating schedules.");
                return;
            }

            var viewModel = new SmartScheduleViewModel(doc)
            {
                SelectedTabIndex = 5 // Directly to Manage & Sync
            };

            var view = new SmartScheduleView(viewModel);

            var helper = new WindowInteropHelper(view)
            {
                Owner = RevitContext.UiApplication.MainWindowHandle
            };

            view.Dispatcher.UnhandledException += (s, args) =>
            {
                LoggingService.LogException("UpdateScheduleCommand.Dispatcher", args.Exception);
                args.Handled = true;
            };

            view.ShowDialog();
        }
        catch (Exception ex)
        {
            LoggingService.LogException("UpdateScheduleCommand", ex);
        }
    }
}
