using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using SmartSchedule.Commands;

namespace SmartSchedule.App;

/// <summary>
/// Manages the Revit Ribbon controls, tabs, and panels for SmartSchedule.
/// Configures a single SmartSchedule button to launch the unified application.
/// </summary>
public static class RibbonManager
{
    public static void Initialize(UIControlledApplication application)
    {
        var panel = application.CreatePanel("SmartSchedule", "SmartSchedule");

        panel.AddPushButton<SmartScheduleCommand>("SmartSchedule")
            .SetImage("/SmartSchedule;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/SmartSchedule;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Open SmartSchedule to import Excel files, configure schedules, and manage synchronization.");
    }
}
