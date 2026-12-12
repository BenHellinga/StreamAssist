using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Input.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Components.Widgets.Background;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Dragging;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



// one canvas's block: its header (its name and size, applied when the box is left, a refused one puts the old one back;
// its address copied or opened in a browser), the corner buttons (collapse, remove; it has no on / off or copy: OBS shows
// it or not), its stage (every widget's preview where its box is, edited like OBS's: CanvasOverlay) and its widgets'
// boxes, front first. A widget card dropped on a box adds one before it (on the drop zone at the end, last); a box dragged
// by its grip moves the same way, from this canvas or another; a copied widget pastes onto the drop zone at the end.
// Clicking a widget on the stage or its box selects it (its box is outlined, its handles show)
public sealed partial class CanvasViewModel : ViewModelBase, IDroppable, IEditButtons, ICommitOnLeave
{
    // private



    private readonly WidgetsComponentModel _model;
    private readonly WidgetsConfigModel _config;
    private readonly CanvasModel _canvas;
    private readonly InputListModel? _inputs;

    [ObservableProperty] private string _nameInput;
    [ObservableProperty] private string _widthInput;
    [ObservableProperty] private string _heightInput;
    [ObservableProperty] private bool _isCollapsed;
    [ObservableProperty] private bool _isDisabled; // off: red outline, its page draws nothing, its widgets don't run
    [ObservableProperty] private WidgetRegionViewModel? _selected; // the region with handles on the stage
    [ObservableProperty] private bool _snaps;
    [ObservableProperty] private double _canvasWidth;
    [ObservableProperty] private double _canvasHeight;
    [ObservableProperty] private string _url;



    // public



    public ObservableCollection<WidgetViewModel> Widgets { get; } // front first
    public ObservableCollection<WidgetRegionViewModel> StageItems { get; } // every widget's regions, front first (a widget's later regions in front)
    public bool HasWidgets => Widgets.Count > 0; // the empty list is hidden, so the stack doesn't space it from the drop zone
    public bool CanCollapse => true;
    public bool CanCopy => false;
    public bool CanToggle => true;



    // constructor



    public CanvasViewModel(WidgetsComponentModel model, WidgetsConfigModel config, CanvasModel canvas, InputListModel? inputs)
    {
        _model = model;
        _config = config;
        _canvas = canvas;
        _inputs = inputs;
        _nameInput = "";
        _widthInput = "";
        _heightInput = "";
        _url = "";
        _isCollapsed = canvas.IsCollapsed;
        _isDisabled = canvas.IsDisabled;
        _snaps = model.Snaps;
        Widgets = [.. canvas.Widgets.Select(NewWidget)];
        StageItems = [];
        ShowCanvas();
        UpdateStage();

        Widgets.CollectionChanged += OnWidgetsChanged;
        _canvas.WidgetInserted += OnWidgetInserted;
        _canvas.WidgetTakenOut += OnWidgetTakenOut;
        _canvas.WidgetMoved += OnWidgetMoved;
        _canvas.NameChanged += OnCanvasChanged;
        _canvas.SizeChanged += OnCanvasChanged;
        _canvas.IsCollapsedChanged += OnCanvasIsCollapsedChanged;
        _canvas.IsDisabledChanged += OnCanvasIsDisabledChanged;
        _model.SnapsChanged += OnSnapsChanged;
        _model.ServerChanged += OnCanvasChanged; // the port is in its address
    }



    // public api



    public bool RepresentsModel(CanvasModel canvas) => canvas == _canvas;



    // ui events



    public void Commit()
    {
        if (!_config.TryRenameCanvas(_canvas, NameInput)) NameInput = _canvas.Name;
        if (!int.TryParse(WidthInput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(HeightInput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var height)
            || !_config.TrySetCanvasSize(_canvas, width, height))
            ShowCanvas();
    }



    // its address, for a browser source in OBS (set to the canvas's size)
    [RelayCommand] private void OnCopyUrlPressed() => _ = BlockClipboard.WriteText?.Invoke(Url);



    // its page in the default browser (to look at it without OBS)
    [RelayCommand]
    private void OnOpenPressed()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"can't open canvas '{_canvas.Name}' in a browser ({ex.Message})");
        }
    }



    [RelayCommand] private void OnHideAllInEditorPressed() { foreach (var widget in _canvas.Widgets) widget.SetIsHiddenInEditor(true); }
    [RelayCommand] private void OnShowAllInEditorPressed() { foreach (var widget in _canvas.Widgets) widget.SetIsHiddenInEditor(false); }



    [RelayCommand] private void OnCollapseButtonPressed() => _canvas.SetIsCollapsed(!_canvas.IsCollapsed);
    [RelayCommand] private void OnRemoveButtonPressed() => _config.TryRemoveCanvas(_canvas);
    [RelayCommand] private void OnToggleButtonPressed() => _canvas.SetIsDisabled(!_canvas.IsDisabled);
    [RelayCommand] private void OnCopyButtonPressed() { }



    partial void OnSelectedChanged(WidgetRegionViewModel? value)
    {
        foreach (var item in StageItems) item.IsSelected = item == value;
        foreach (var widget in Widgets) widget.IsSelected = widget == value?.Owner;
    }



    // drag drop



    public object? GetDragPayload() => null; // canvases stay in the order they were made



    public bool CanAcceptDropPayload(object payload) =>
        payload is NewWidgetPayload || payload is WidgetCopy || payload is WidgetDragPayload dragged && _config.CanvasOf(dragged.Widget) != null;



    // zoneContext is the box it was dropped on (it goes before that one), or nothing for the zone at the end
    public void OnDroppedOn(object payload, object? zoneContext)
    {
        var index = zoneContext is WidgetViewModel before ? Widgets.IndexOf(before) : Widgets.Count;
        if (index < 0) index = Widgets.Count;

        if (payload is NewWidgetPayload card) _config.TryAddWidget(_canvas, card.Kind, index, out _);
        else if (payload is WidgetDragPayload dragged) _config.TryMoveWidget(dragged.Widget, _canvas, index);
        else if (payload is WidgetCopy copy) _config.TryPasteWidget(_canvas, copy.Widget, index);
    }



    // model events



    private void OnWidgetInserted(WidgetModel widget, int index) => Widgets.Insert(index, NewWidget(widget));



    private void OnWidgetTakenOut(WidgetModel widget)
    {
        if (Widgets.FirstOrDefault(w => w.RepresentsModel(widget)) is not { } viewModel) return;

        if (Selected?.Owner == viewModel) Selected = null;
        Widgets.Remove(viewModel);
        viewModel.Dispose();
    }



    private void OnWidgetMoved(WidgetModel _, int from, int to) => Widgets.Move(from, to);



    private void OnWidgetsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasWidgets));
        UpdateStage();
    }



    private void OnCanvasChanged() => ShowCanvas();



    private void OnCanvasIsCollapsedChanged(bool isCollapsed) => IsCollapsed = isCollapsed;



    private void OnCanvasIsDisabledChanged(bool isDisabled) => IsDisabled = isDisabled;



    private void OnSnapsChanged() => Snaps = _model.Snaps;



    // helpers



    private WidgetViewModel NewWidget(WidgetModel widget) => new(_config, _canvas, widget, _inputs, region => Selected = region);



    private void ShowCanvas()
    {
        NameInput = _canvas.Name;
        WidthInput = _canvas.Width.ToString(CultureInfo.InvariantCulture);
        HeightInput = _canvas.Height.ToString(CultureInfo.InvariantCulture);
        CanvasWidth = _canvas.Width;
        CanvasHeight = _canvas.Height;
        Url = WidgetManager.CanvasUrlOf(_model.Port, _canvas.Name);
    }



    // the stage's items in order, the first drawn in front
    private void UpdateStage()
    {
        var items = Widgets.SelectMany(w => w.Regions.Reverse()).ToList();
        if (!items.SequenceEqual(StageItems))
        {
            StageItems.Clear();
            foreach (var item in items) StageItems.Add(item);
        }
        for (var i = 0; i < items.Count; i++) items[i].StageLayer = items.Count - i;
    }



    // disposal



    public override void Dispose()
    {
        Widgets.CollectionChanged -= OnWidgetsChanged;
        _canvas.WidgetInserted -= OnWidgetInserted;
        _canvas.WidgetTakenOut -= OnWidgetTakenOut;
        _canvas.WidgetMoved -= OnWidgetMoved;
        _canvas.NameChanged -= OnCanvasChanged;
        _canvas.SizeChanged -= OnCanvasChanged;
        _canvas.IsCollapsedChanged -= OnCanvasIsCollapsedChanged;
        _canvas.IsDisabledChanged -= OnCanvasIsDisabledChanged;
        _model.SnapsChanged -= OnSnapsChanged;
        _model.ServerChanged -= OnCanvasChanged;
        foreach (var widget in Widgets) widget.Dispose();
    }
}
