using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StreamAssist.Components.Widgets.Model;



// one canvas of the Widgets tab: a browser source in OBS (http://127.0.0.1:<port>/canvas/<name>, set to its size),
// holding its widgets, each in its box. Its widgets are listed front first (the top one is drawn over the rest, like
// OBS's sources). Turned off, its page draws nothing (no frames, so OBS renders nothing) and every widget on it counts as
// off too (told by its config). It has no show / hide of its own: OBS shows it or not. Its name and the widgets in it are
// changed through its config (names are unique there)
public sealed class CanvasModel
{
    // constants



    public const int MinSize = 100;
    public const int MaxSize = 7680;
    public const int DefaultWidth = 1920;
    public const int DefaultHeight = 1080;



    // private



    private string _name;
    private int _width;
    private int _height;
    private bool _isCollapsed;
    private bool _isDisabled;
    private readonly List<WidgetModel> _widgets;



    // public



    [JsonIgnore] public string Name => _name;
    [JsonIgnore] public int Width => _width;
    [JsonIgnore] public int Height => _height;
    [JsonIgnore] public bool IsCollapsed => _isCollapsed;
    [JsonIgnore] public bool IsDisabled => _isDisabled;
    [JsonIgnore] public IReadOnlyList<WidgetModel> Widgets => _widgets; // front first



    // json



    [JsonInclude] [JsonPropertyName("name")]
    private string JsonName
    {
        get => _name;
        set => _name = value?.Trim() ?? "";
    }

    [JsonInclude] [JsonPropertyName("width")]
    private int JsonWidth
    {
        get => _width;
        set => _width = value is >= MinSize and <= MaxSize ? value : DefaultWidth;
    }

    [JsonInclude] [JsonPropertyName("height")]
    private int JsonHeight
    {
        get => _height;
        set => _height = value is >= MinSize and <= MaxSize ? value : DefaultHeight;
    }

    [JsonInclude] [JsonPropertyName("isCollapsed")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private bool JsonIsCollapsed
    {
        get => _isCollapsed;
        set => _isCollapsed = value;
    }

    [JsonInclude] [JsonPropertyName("isDisabled")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private bool JsonIsDisabled
    {
        get => _isDisabled;
        set => _isDisabled = value;
    }

    [JsonInclude] [JsonPropertyName("widgets")]
    private List<WidgetModel> JsonWidgets
    {
        get => _widgets;
        set
        {
            _widgets.Clear();
            _widgets.AddRange(value);
        }
    }



    // events



    public event Action? NameChanged;
    public event Action? SizeChanged;
    public event Action<bool>? IsCollapsedChanged;
    public event Action<bool>? IsDisabledChanged;
    public event Action<WidgetModel, int>? WidgetInserted; // added, pasted, or moved here from another canvas
    public event Action<WidgetModel>? WidgetTakenOut; // removed, or moved to another canvas
    public event Action<WidgetModel, int, int>? WidgetMoved; // another place in this canvas: where it was, where it is now
    public event Action? LayoutChanged; // anything its page's frames are laid out by (not its widgets' boxes: those are theirs)
    public event Action? Changed; // anything of its own saved changed



    // constructor



    public CanvasModel()
    {
        _name = "";
        _width = DefaultWidth;
        _height = DefaultHeight;
        _isCollapsed = false;
        _isDisabled = false;
        _widgets = [];
    }



    public CanvasModel(string name, int width, int height) : this()
    {
        _name = name;
        _width = width;
        _height = height;
    }



    // public api



    // where a widget of this canvas is drawn: its box, or the whole canvas while it fills it
    public WidgetBox RectOf(WidgetModel widget, int region = 0) =>
        widget.BoxOf(region) is { FillsCanvas: true } ? new(0, 0, _width, _height) : widget.BoxOf(region);



    public void SetIsCollapsed(bool isCollapsed)
    {
        if (isCollapsed == _isCollapsed) return;

        _isCollapsed = isCollapsed;
        IsCollapsedChanged?.Invoke(isCollapsed);
        Changed?.Invoke();
    }



    // on / off: off, its page draws nothing and its widgets don't run (their own on / off is kept for when it's back on)
    public void SetIsDisabled(bool isDisabled)
    {
        if (isDisabled == _isDisabled) return;

        _isDisabled = isDisabled;
        IsDisabledChanged?.Invoke(isDisabled);
        LayoutChanged?.Invoke();
        Changed?.Invoke();
    }



    // the config's (it checks names and sizes, and keeps widget names unique across its canvases)



    internal void SetName(string name)
    {
        if (name == _name) return;

        _name = name;
        NameChanged?.Invoke();
        LayoutChanged?.Invoke();
        Changed?.Invoke();
    }



    internal void SetSize(int width, int height)
    {
        if (width == _width && height == _height) return;

        _width = width;
        _height = height;
        SizeChanged?.Invoke();
        LayoutChanged?.Invoke();
        Changed?.Invoke();
    }



    internal void Insert(WidgetModel widget, int index)
    {
        var at = Math.Clamp(index, 0, _widgets.Count);
        _widgets.Insert(at, widget);
        WidgetInserted?.Invoke(widget, at);
        LayoutChanged?.Invoke();
        Changed?.Invoke();
    }



    internal bool TakeOut(WidgetModel widget)
    {
        if (!_widgets.Remove(widget)) return false;

        WidgetTakenOut?.Invoke(widget);
        LayoutChanged?.Invoke();
        Changed?.Invoke();
        return true;
    }



    // to just before the widget now at index (the end if it's past it)
    internal void Move(WidgetModel widget, int index)
    {
        var from = _widgets.IndexOf(widget);
        if (from < 0) return;

        var to = Math.Clamp(index > from ? index - 1 : index, 0, _widgets.Count - 1);
        if (to == from) return;

        _widgets.RemoveAt(from);
        _widgets.Insert(to, widget);
        WidgetMoved?.Invoke(widget, from, to);
        LayoutChanged?.Invoke();
        Changed?.Invoke();
    }
}
