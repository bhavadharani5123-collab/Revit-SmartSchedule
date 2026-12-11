using System;
using System.Windows;
using SmartSchedule.Services;
using SmartSchedule.ViewModels;

namespace SmartSchedule.Views;

/// <summary>
/// Code-behind for AddTablesDialog.
/// </summary>
public partial class AddTablesDialog : Window
{
    public AddTablesDialog(AddTablesViewModel viewModel)
    {
        try
        {
            LoggingService.LogDiagnostic("AddTablesDialog", "InitializeComponent() starting...");
            InitializeComponent();
            LoggingService.LogDiagnostic("AddTablesDialog", "InitializeComponent() completed.");
        }
        catch (Exception ex)
        {
            LoggingService.LogDiagnostic("AddTablesDialog", $"InitializeComponent() failed: {ex.GetType().FullName}: {ex.Message}", ex);
            throw;
        }

        DataContext = viewModel;

        viewModel.RequestClose += OnViewModelRequestClose;
    }

    private void OnViewModelRequestClose(object? sender, bool result)
    {
        try
        {
            // Setting DialogResult closes the window and returns from ShowDialog().
            DialogResult = result;
        }
        catch (Exception ex)
        {
            // DialogResult setter throws if the window is not shown as a dialog,
            // or if it is already closed. Fall back to Close() in that case.
            LoggingService.LogDiagnostic("AddTablesDialog", $"Setting DialogResult failed: {ex.Message}. Closing directly.");
            try { Close(); } catch { /* ignore */ }
        }
    }
}
