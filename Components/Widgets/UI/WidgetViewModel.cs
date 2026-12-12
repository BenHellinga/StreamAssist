using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Input.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Utilities;

namespace StreamAssist.Components.Widgets.UI;



// one widget's box under its canvas: its header row (the name, applied when the box is left, a refused one puts the old
// one back; shown / hidden on stream; shown / hidden on the stage; Canvas Properties ▸ opening a row per region under
// it), the corner buttons blocks and docks have (copy, collapse, on / off, drag, remove), then its kind's settings and
// queue (Body). Its regions (Regions) are also its previews on its canvas's stage
public partial class WidgetViewModel : ViewModelBase, IEditButtons, ICommitOnLeave
{
    // private



    private readonly WidgetsConfigModel _config;
    private readonly CanvasModel _canvas;
    private readonly WidgetModel _widget;
    private readonly ViewModelBase _body;
    private readonly Action<WidgetRegionViewModel> _select; // its canvas selects one of its regions

    [ObservableProperty] private string _nameInput;
    [ObservableProperty] private bool _isDisabled; // red, nothing changes it
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HideButtonText))] private bool _isHidden; // its page draws nothing
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(EditorButtonText))] private bool _isHiddenInEditor; // not on the stage
    [ObservableProperty] private bool _isCollapsed; // only its header shows
    [ObservableProperty] private bool _isSelected; // one of its regions has handles on its canvas
    [ObservableProperty] private bool _isPropertiesOpen; // its regions' rows show



    // public



    public ViewModelBase Body => _body;
    public WidgetModel Widget => _widget;
    public string Name => _widget.Name;
    public IReadOnlyList<WidgetRegionViewModel> Regions { get; } // in order (the canvas draws later ones in front)
    public string HideButtonText => IsHidden ? "Show on Stream" : "Hide on Stream"; // what pressing it does
    public string EditorButtonText => IsHiddenInEditor ? "Show in Editor" : "Hide in Editor";
    public bool CanCollapse => true;
    public bool CanCopy => true;
    public bool CanToggle => true;



    // constructor



    public WidgetViewModel(WidgetsConfigModel config, CanvasModel canvas, WidgetModel widget, InputListModel? inputs, Action<WidgetRegionViewModel> select)
    {
        _config = config;
        _canvas = canvas;
        _widget = widget;
        _select = select;
        _body = widget switch
        {
            WheelWidget wheel => new WheelBodyViewModel(wheel),
            MicBounceWidget bounce => new MicBounceBodyViewModel(bounce, inputs),
            PlinkoWidget plinko => new PlinkoBodyViewModel(plinko),
            DiceWidget dice => new DiceBodyViewModel(dice),
            ClipWidget clip => new ClipBodyViewModel(clip),
            ImagePartyWidget party => new ImagePartyBodyViewModel(party),
            AlertWidget alert => new AlertBodyViewModel(alert),
            MeterWidget meter => new MeterBodyViewModel(meter),
            _ => throw new ArgumentException($"no view for widget kind {widget.Kind}"),
        };

        _nameInput = _widget.Name;
        _isDisabled = _widget.IsOwnDisabled; // its own button's (red outline); its canvas's off shows on the canvas box
        _isHidden = _widget.IsHidden;
        _isHiddenInEditor = _widget.IsHiddenInEditor;
        _isCollapsed = _widget.IsCollapsed;
        Regions = [.. Enumerable.Range(0, widget.RegionCount).Select(region => new WidgetRegionViewModel(canvas, widget, region, this,
            _body is MeterBodyViewModel meter && region == MeterWidget.AlarmRegion ? meter.AlarmStage : _body))];

        SubscribeToWidget(_widget);
        _canvas.SizeChanged += OnCanvasSizeChanged;
    }



    // public api



    public bool RepresentsModel(WidgetModel widget) => widget == _widget;



    // ui events



    public void Commit()
    {
        if (!_config.TryRenameWidget(_widget, NameInput)) NameInput = _widget.Name;
    }



    // its box was clicked: its first region is the one selected on its canvas (unless one of its regions already is)
    public void Select()
    {
        if (!IsSelected) _select(Regions[0]);
    }



    public void Select(WidgetRegionViewModel region) => _select(region);



    [RelayCommand] private void OnPropertiesTogglePressed() => IsPropertiesOpen = !IsPropertiesOpen;



    [RelayCommand] private void OnHidePressed() => _widget.SetIsHidden(!_widget.IsHidden);



    [RelayCommand] private void OnEditorHidePressed() => _widget.SetIsHiddenInEditor(!_widget.IsHiddenInEditor);



    [RelayCommand] private void OnToggleButtonPressed() => _widget.SetIsDisabled(!_widget.IsOwnDisabled);



    [RelayCommand] private void OnCollapseButtonPressed() => _widget.SetIsCollapsed(!_widget.IsCollapsed);



    // the widget as it's saved (its kind first), pasted onto the list's drop zone
    [RelayCommand] private void OnCopyButtonPressed() => BlockClipboard.Copy(WidgetCopy.Kind, JsonSerializer.SerializeToElement<WidgetModel>(_widget));



    [RelayCommand] private void OnRemoveButtonPressed() => _config.TryRemoveWidget(_widget);



    // drag drop



    public object? GetDragPayload() => new WidgetDragPayload(_widget);



    // model events



    private void OnWidgetNameChanged()
    {
        NameInput = _widget.Name;
        OnPropertyChanged(nameof(Name));
        ShowRegionStates();
    }



    private void OnWidgetBoxChanged() => ShowBoxes();



    private void OnCanvasSizeChanged() => ShowBoxes(); // filling it, it's drawn at its new size



    private void OnWidgetIsDisabledChanged(bool _)
    {
        IsDisabled = _widget.IsOwnDisabled;
        ShowRegionStates();
    }



    private void OnWidgetIsHiddenChanged(bool isHidden)
    {
        IsHidden = isHidden;
        ShowRegionStates();
    }



    private void OnWidgetIsHiddenInEditorChanged(bool isHidden)
    {
        IsHiddenInEditor = isHidden;
        ShowRegionStates();
    }



    private void OnWidgetIsCollapsedChanged(bool isCollapsed) => IsCollapsed = isCollapsed;



    // helpers



    private void SubscribeToWidget(WidgetModel widget)
    {
        widget.NameChanged += OnWidgetNameChanged;
        widget.IsDisabledChanged += OnWidgetIsDisabledChanged;
        widget.IsHiddenChanged += OnWidgetIsHiddenChanged;
        widget.IsHiddenInEditorChanged += OnWidgetIsHiddenInEditorChanged;
        widget.IsCollapsedChanged += OnWidgetIsCollapsedChanged;
        widget.BoxChanged += OnWidgetBoxChanged;
    }



    private void UnsubscribeFromWidget(WidgetModel widget)
    {
        widget.NameChanged -= OnWidgetNameChanged;
        widget.IsDisabledChanged -= OnWidgetIsDisabledChanged;
        widget.IsHiddenChanged -= OnWidgetIsHiddenChanged;
        widget.IsHiddenInEditorChanged -= OnWidgetIsHiddenInEditorChanged;
        widget.IsCollapsedChanged -= OnWidgetIsCollapsedChanged;
        widget.BoxChanged -= OnWidgetBoxChanged;
    }



    private void ShowBoxes()
    {
        foreach (var region in Regions) region.ShowBox();
    }



    private void ShowRegionStates()
    {
        foreach (var region in Regions) region.ShowState();
    }



    // disposal



    public override void Dispose()
    {
        UnsubscribeFromWidget(_widget);
        _canvas.SizeChanged -= OnCanvasSizeChanged;
        _body.Dispose();
    }
}
