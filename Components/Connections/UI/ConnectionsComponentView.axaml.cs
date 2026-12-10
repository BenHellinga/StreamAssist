using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Connections.UI;



public partial class ConnectionsComponentView : ViewBase
{
    public ConnectionsComponentView()
    {
        InitializeComponent();
        CommitOnLeave.Attach(this); // the discord webhook applies when its box is left
    }
}
