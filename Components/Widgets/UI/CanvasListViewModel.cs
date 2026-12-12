using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Input.Model;
using StreamAssist.Components.Widgets.Background;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



// the Widgets tab's canvases, top to bottom (the config in use's), each a block with its stage and widget boxes, then
// the box a new canvas's name is typed into. Above them, the stages' settings (snapping). With no config, a page that
// says to make one
public sealed partial class CanvasListViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly WidgetsComponentModel _model;
    private readonly InputListModel? _inputs;
    private readonly ConfigBarViewModel _configBar;
    private WidgetsConfigModel? _config; // the one shown

    [ObservableProperty] private string _newCanvasName;
    [ObservableProperty] private bool _snaps;



    // public



    public ObservableCollection<CanvasViewModel> Canvases { get; }
    public ConfigBarViewModel ConfigBar => _configBar; // one config for the whole tab
    public NoConfigViewModel NoConfig { get; } = new(); // shown instead of the canvases while there's no config
    public bool HasConfig => _config != null;



    // a copied widget pastes as a WidgetCopy (BlockClipboard)
    static CanvasListViewModel()
    {
        BlockClipboard.RegisterKind(WidgetCopy.Kind, data => System.Text.Json.JsonSerializer.Deserialize<WidgetModel>(data) is { } widget ? new WidgetCopy(widget) : null);
    }



    // constructor



    public CanvasListViewModel(WidgetsComponentModel model, InputListModel? inputs)
    {
        _model = model;
        _inputs = inputs;
        _configBar = new(_model.Configs, WidgetsSaveManager.FileName);
        _newCanvasName = "";
        _snaps = model.Snaps;
        Canvases = [];

        ShowConfig();
        _model.Configs.ListChanged += OnConfigsChanged;
        _model.SnapsChanged += OnSnapsChanged;
    }



    // ui events



    // a new canvas's name typed: it's made (the box empties), a refused one stays to be fixed
    public void Commit()
    {
        if (_config == null || NewCanvasName.Trim() == "") return;
        if (_config.TryAddCanvas(NewCanvasName, out _)) NewCanvasName = "";
    }



    partial void OnSnapsChanged(bool value) => _model.SetSnaps(value);



    // model events



    private void OnConfigsChanged()
    {
        if (_model.Config != _config) ShowConfig();
    }



    private void OnCanvasAdded(CanvasModel canvas, int index) => Canvases.Insert(index, new CanvasViewModel(_model, _config!, canvas, _inputs));



    private void OnCanvasRemoved(CanvasModel canvas)
    {
        if (Canvases.FirstOrDefault(c => c.RepresentsModel(canvas)) is not { } viewModel) return;

        Canvases.Remove(viewModel);
        viewModel.Dispose();
    }



    private void OnSnapsChanged() => Snaps = _model.Snaps;



    // helpers



    // the config in use's canvases (none: the "create a config" page)
    private void ShowConfig()
    {
        if (_config != null)
        {
            _config.CanvasAdded -= OnCanvasAdded;
            _config.CanvasRemoved -= OnCanvasRemoved;
        }

        foreach (var canvas in Canvases) canvas.Dispose();
        Canvases.Clear();

        _config = _model.Config;
        OnPropertyChanged(nameof(HasConfig));
        if (_config == null) return;

        foreach (var canvas in _config.Canvases) Canvases.Add(new CanvasViewModel(_model, _config, canvas, _inputs));
        _config.CanvasAdded += OnCanvasAdded;
        _config.CanvasRemoved += OnCanvasRemoved;
    }



    // disposal



    public override void Dispose()
    {
        _model.Configs.ListChanged -= OnConfigsChanged;
        _model.SnapsChanged -= OnSnapsChanged;
        if (_config != null)
        {
            _config.CanvasAdded -= OnCanvasAdded;
            _config.CanvasRemoved -= OnCanvasRemoved;
        }

        foreach (var canvas in Canvases) canvas.Dispose();
        _configBar.Dispose();
    }
}
