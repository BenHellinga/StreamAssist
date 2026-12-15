using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Chatbot.UI;



public partial class CommandTableView : ViewBase
{
    public CommandTableView()
    {
        InitializeComponent();
        CommitOnLeave.Attach(this); // each box applies when it's left
    }
}
