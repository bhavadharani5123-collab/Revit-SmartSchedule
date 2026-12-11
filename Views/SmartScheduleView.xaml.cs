using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SmartSchedule.ViewModels;

namespace SmartSchedule.Views;

public partial class SmartScheduleView : Window
{
    private readonly SmartScheduleViewModel _viewModel;

    public SmartScheduleView(SmartScheduleViewModel viewModel)
    {
        try
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = viewModel;
        }
        catch (Exception ex)
        {
            Services.LoggingService.LogException("SmartScheduleView.InitializeComponent", ex);
            throw;
        }
    }

    private void BatchActionsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.ContextMenu != null)
        {
            element.ContextMenu.PlacementTarget = element;
            element.ContextMenu.Placement = PlacementMode.Bottom;
            element.ContextMenu.IsOpen = true;
        }
    }

    private void DropZone_PreviewDragOver(object sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        }
        catch
        {
            // Suppress drag-over exception
        }
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    _viewModel.AddFiles(files);
                }
            }
        }
        catch (Exception ex)
        {
            Services.LoggingService.LogException("SmartScheduleView.DropZone_Drop", ex);
        }
    }

    private void DropZone_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _viewModel.BrowseWatermarkCommand.Execute(null);
        }
    }
}