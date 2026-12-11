using Nice3point.Revit.Toolkit.External;

namespace SmartSchedule.App;

/// <summary>
/// Application entry point invoked on Revit startup.
/// </summary>
[UsedImplicitly]
public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        RibbonManager.Initialize(Application);
    }
}
