using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



public partial class CanvasListView : ViewBase
{
    public CanvasListView()
    {
        InitializeComponent();
        CommitOnLeave.Attach(this); // the new canvas box, and each canvas's name and size, apply when they're left
    }
}
