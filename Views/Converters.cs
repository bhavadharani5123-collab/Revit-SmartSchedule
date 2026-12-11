using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SmartSchedule.Models;
using MediaColor = System.Windows.Media.Color;
using WpfVisibility = System.Windows.Visibility;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace SmartSchedule.Views;

public class StatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is SyncStatus status)
        {
            return status switch
            {
                SyncStatus.Linked => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#10B981")),
                SyncStatus.Updated => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#10B981")),
                SyncStatus.OutOfDate => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F59E0B")),
                SyncStatus.Ready => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#0284C7")),
                SyncStatus.Processing => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#6366F1")),
                SyncStatus.Warning => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F97316")),
                SyncStatus.Failed => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EF4444")),
                SyncStatus.Unlinked => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#64748B")),
                _ => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#94A3B8"))
            };
        }

        if (value is ActivityResult actResult)
        {
            return actResult switch
            {
                ActivityResult.Success => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#10B981")),
                ActivityResult.Warning => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F59E0B")),
                ActivityResult.Error => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EF4444")),
                _ => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#0284C7"))
            };
        }

        return new SolidColorBrush(Colors.Gray);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class StatusToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is SyncStatus status)
        {
            return status switch
            {
                SyncStatus.Linked => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#ECFDF5")),
                SyncStatus.Updated => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#ECFDF5")),
                SyncStatus.OutOfDate => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#FFFBEB")),
                SyncStatus.Ready => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F0F9FF")),
                SyncStatus.Processing => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#EEF2FF")),
                SyncStatus.Warning => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#FFF7ED")),
                SyncStatus.Failed => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#FEF2F2")),
                SyncStatus.Unlinked => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F8FAFC")),
                _ => new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString("#F1F5F9"))
            };
        }

        return new SolidColorBrush(Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class IntToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int intVal && parameter != null)
        {
            if (int.TryParse(parameter.ToString(), out int targetIndex))
            {
                return intVal == targetIndex ? WpfVisibility.Visible : WpfVisibility.Collapsed;
            }
        }
        return WpfVisibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class BooleanToVisibilityInvertConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b)
        {
            return b ? WpfVisibility.Collapsed : WpfVisibility.Visible;
        }
        return WpfVisibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isEmpty = string.IsNullOrEmpty(value as string);
        return isEmpty ? WpfVisibility.Visible : WpfVisibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool invert = parameter?.ToString() == "Invert";
        int count = value is int c ? c : 0;
        bool isEmpty = count == 0;
        if (invert) return isEmpty ? WpfVisibility.Collapsed : WpfVisibility.Visible;
        return isEmpty ? WpfVisibility.Visible : WpfVisibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

public class NotEmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool notEmpty = !string.IsNullOrWhiteSpace(value as string);
        return notEmpty ? WpfVisibility.Visible : WpfVisibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
}

