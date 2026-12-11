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
/// Direct command to launch schedule configuration workflow.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class CreateScheduleCommand : ExternalCommand
{
    public override void Execute()
    {
        try
        {
            var doc = RevitContext.ActiveDocument;

            if (doc == null)
            {
                TaskDialog.Show("SmartSchedule", "Please open a Revit project before configuring schedules.");
                return;
            }

            var viewModel = new SmartScheduleViewModel(doc)
            {
                SelectedTabIndex = 3 // Directly to Configure Schedules
            };

            var view = new SmartScheduleView(viewModel);

            var helper = new WindowInteropHelper(view)
            {
                Owner = RevitContext.UiApplication.MainWindowHandle
            };

            view.Dispatcher.UnhandledException += (s, args) =>
            {
                LoggingService.LogException("CreateScheduleCommand.Dispatcher", args.Exception);
                args.Handled = true;
            };

            view.ShowDialog();
        }
        catch (Exception ex)
        {
            LoggingService.LogException("CreateScheduleCommand", ex);
        }
    }
}
