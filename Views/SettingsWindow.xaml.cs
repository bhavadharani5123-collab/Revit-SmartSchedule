using System.Windows;
using SmartSchedule.ViewModels;

namespace SmartSchedule.Views;

/// <summary>
/// Interaction logic for SettingsWindow.xaml
/// </summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.RequestClose = (saved) =>
        {
            try
            {
                DialogResult = saved;
            }
            catch
            {
                // In case window is shown non-modally
            }
            Close();
        };
    }
}
