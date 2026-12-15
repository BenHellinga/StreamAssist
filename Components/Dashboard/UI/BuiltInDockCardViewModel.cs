using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using StreamAssist.Components.Dashboard.Model;
using StreamAssist.Core.Dragging;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Dashboard.UI;



// a built-in dock in the dock list's Built-in section: what goes to it, and whether the dashboard in use shows it. Off
// the dashboard it's dragged there to show it (it kept running meanwhile, its card says what's on it); on the dashboard
// its card is dimmed and doesn't drag (it shows once)
public sealed partial class BuiltInDockCardViewModel : ViewModelBase, IDraggable
{
    // private



    private readonly DashboardComponentModel _model;
    private readonly DockModel _dock;
    private DashboardConfigModel? _config; // the one listened to (in use)

    [ObservableProperty] private bool _isPlaced;
    [ObservableProperty] private string _description;



    // public



    public string Name => _dock.Name;



    // constructor



    public BuiltInDockCardViewModel(DashboardComponentModel model, DockModel dock)
    {
        _model = model;
        _dock = dock;
        _description = "";
        ListenToConfig();
        Show();

        _model.Configs.ListChanged += OnConfigsChanged;
        _dock.Timers.TimersChanged += Show;
        _dock.Sounds.SoundsChanged += Show;
        _dock.IsDisabledChanged += OnDockIsDisabledChanged;
    }



    // drag drop



    public object? GetDragPayload() => IsPlaced || _model.Config == null ? null : new BuiltInDockPayload(_dock);



    // model events



    private void OnConfigsChanged()
    {
        ListenToConfig();
        Show();
    }



    private void OnDockIsDisabledChanged(bool _) => Show();



    // helpers



    private void ListenToConfig()
    {
        if (_config == _model.Config) return;
        if (_config != null) _config.LayoutChanged -= Show;
        _config = _model.Config;
        if (_config != null) _config.LayoutChanged += Show;
    }



    // what goes to it, then (off the dashboard) what's on it now, so nothing runs unseen
    private void Show()
    {
        IsPlaced = _config?.IsPlaced(_dock) == true;

        var what = _dock.Kind == DockKind.Timer ? "Timers started with no dock"
            : _dock.Id == DockModel.TtsId ? "Speech with no dock, one at a time"
            : _dock.Id == DockModel.AppConsoleId ? "The app console: what went wrong"
            : _dock.Id == DockModel.ChatCursorId ? "The chat cursor: a message picked in recent chat (Twitch.ChatCursor in scripts)"
            : "Sounds with no dock, all at once";
        var running = _dock.Kind == DockKind.Timer ? _dock.Timers.Timers.Count : _dock.Sounds.Sounds.Count;
        var state = _dock.IsDisabled ? "Off: what's sent to it does nothing"
            : IsPlaced ? "On the dashboard"
            : _dock.Kind is DockKind.Console or DockKind.ChatCursor ? "Not on the dashboard"
            : running == 0 ? "Not on the dashboard, nothing running"
            : $"Not on the dashboard, {running} {(_dock.Kind == DockKind.Timer ? "timer" : "sound")}{(running == 1 ? "" : "s")} running";
        Description = $"{what}. {state}";
    }



    // disposal



    public override void Dispose()
    {
        _model.Configs.ListChanged -= OnConfigsChanged;
        if (_config != null) _config.LayoutChanged -= Show;
        _dock.Timers.TimersChanged -= Show;
        _dock.Sounds.SoundsChanged -= Show;
        _dock.IsDisabledChanged -= OnDockIsDisabledChanged;
    }
}
