using System;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using CommunityToolkit.Mvvm.ComponentModel;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Utilities;

namespace StreamAssist.Components.Widgets.UI;



// one region of a widget (most have one; a meter has its Meter and its Alarm): its preview on its canvas's stage (where
// it's drawn, Stage*; the outline and handles over it, CanvasOverlay), and its row under the widget's Canvas Properties
// (its box typed, or ticked to fill the canvas; applied when the box is left, a refused one is put back)
public sealed partial class WidgetRegionViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly CanvasModel _canvas;
    private readonly WidgetModel _widget;
    private readonly int _region;
    private readonly WidgetViewModel _owner;
    private readonly CallbackBlocker _fillBlocker; // stops the Fill Canvas box writing back what it was just given

    [ObservableProperty] private string _xInput;
    [ObservableProperty] private string _yInput;
    [ObservableProperty] private string _widthInput;
    [ObservableProperty] private string _heightInput;
    [ObservableProperty] private string _angleInput;
    [ObservableProperty] private bool _fillsCanvas;
    [ObservableProperty] private bool _isSelected; // the one with handles on its canvas
    [ObservableProperty] private double _stageX; // where it's drawn on its canvas (its box, or the whole canvas while it fills it)
    [ObservableProperty] private double _stageY;
    [ObservableProperty] private double _stageWidth;
    [ObservableProperty] private double _stageHeight;
    [ObservableProperty] private ITransform? _stageTransform; // turned round its middle
    [ObservableProperty] private int _stageLayer; // in front of the ones listed after it



    // public



    public WidgetViewModel Owner => _owner;
    public int Region => _region;
    public string RegionName => _widget.RegionNames[_region];
    public bool HasRegionName => _widget.RegionCount > 1; // its row is labelled (Meter:, Alarm:)
    public string RegionLabel => RegionName + ":";
    public string Name => HasRegionName ? $"{_widget.Name} · {RegionName}" : _widget.Name; // on the stage
    public object Preview { get; } // what the stage draws (its kind's template)
    public WidgetBox Box => _widget.BoxOf(_region);
    public WidgetBox Rect => _canvas.RectOf(_widget, _region); // where it's drawn on its canvas
    public bool BoxIsTyped => !FillsCanvas; // its position and size boxes (filling its canvas, it has none)
    public bool IsDisabled => _widget.IsDisabled;
    public double StageOpacity => _widget.IsHidden || _widget.IsDisabled ? 0.35 : 1; // not on stream: its preview is faint
    public bool IsOnStage => !_widget.IsHiddenInEditor;
    public bool CanGrab => !_widget.IsHiddenInEditor && !Rect.FillsCanvas; // can be picked and dragged on the stage



    // constructor



    public WidgetRegionViewModel(CanvasModel canvas, WidgetModel widget, int region, WidgetViewModel owner, object preview)
    {
        _canvas = canvas;
        _widget = widget;
        _region = region;
        _owner = owner;
        _fillBlocker = new();
        Preview = preview;
        _xInput = "";
        _yInput = "";
        _widthInput = "";
        _heightInput = "";
        _angleInput = "";
        ShowBox();
    }



    // public api



    public bool SetBox(WidgetBox box) => _widget.TrySetBox(_region, box);



    // its box clicked on the stage: it's the one selected (with handles)
    public void Select() => _owner.Select(this);



    // its widget changed: its box, its name, or something its preview's look depends on
    public void ShowBox()
    {
        var box = Box;
        XInput = Format(box.X);
        YInput = Format(box.Y);
        WidthInput = Format(box.Width);
        HeightInput = Format(box.Height);
        AngleInput = Format(box.Rotation);
        _fillBlocker.Block();
        FillsCanvas = box.FillsCanvas;
        _fillBlocker.Unblock();

        var rect = Rect;
        StageX = rect.X;
        StageY = rect.Y;
        StageWidth = rect.Width;
        StageHeight = rect.Height;
        StageTransform = rect.Rotation == 0 ? null : TransformOperations.Parse($"rotate({rect.Rotation.ToString(CultureInfo.InvariantCulture)}deg)");
        OnPropertyChanged(nameof(Rect));
    }



    public void ShowState()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(StageOpacity));
        OnPropertyChanged(nameof(IsOnStage));
        OnPropertyChanged(nameof(CanGrab));
    }



    // ui events



    public void Commit()
    {
        if (TryParse(XInput, out var x) && TryParse(YInput, out var y) && TryParse(WidthInput, out var width)
            && TryParse(HeightInput, out var height) && TryParse(AngleInput, out var angle))
            SetBox(Box with { X = x, Y = y, Width = width, Height = height, Rotation = angle });
        ShowBox(); // refused ones put back, typed ones tidied
    }



    // ticked, it's drawn over its whole canvas (its box is kept for when it's unticked)
    partial void OnFillsCanvasChanged(bool value)
    {
        OnPropertyChanged(nameof(BoxIsTyped));
        if (_fillBlocker.IsBlocked()) return;
        SetBox(Box with { FillsCanvas = value });
    }



    // helpers



    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);



    // disposal



    public override void Dispose() { } // nothing listened to: its widget's view model tells it
}
