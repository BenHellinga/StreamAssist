using Avalonia.Input;
using Avalonia.Interactivity;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



public partial class WidgetView : ViewBase
{
    public WidgetView()
    {
        InitializeComponent();
        CommitOnLeave.Attach(this); // the name, settings and option boxes apply when they're left

        // clicking anywhere in the box selects it on its canvas's stage (its buttons and boxes still work as well)
        AddHandler(PointerPressedEvent, (_, _) => (DataContext as WidgetViewModel)?.Select(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}
