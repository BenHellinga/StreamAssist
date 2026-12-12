using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Components.Widgets.Model;



// what a widget is (the widget list's cards, in this order), saved by name
[JsonConverter(typeof(JsonStringEnumConverter<WidgetKind>))]
public enum WidgetKind { MicBounce, Wheel, Plinko, Dice, Alert, Clip, ImageParty, Meter }



// one widget on the Widgets tab: something drawn on stream, in its box on a canvas (each canvas is a browser source in
// OBS, served by the WidgetManager; the widget's page sits in a frame the box's size), with its own settings. Its name
// is what blocks and scripts find it by (unique in its config, across its canvases). Turned off, it doesn't run (its page shows nothing, no sound, no spins,
// no listening), but its settings can still be changed, from its box or by blocks. Hidden, it still runs (spins, sounds,
// its preview), its page just draws nothing, so it can be tested off stream. Wheels, plinko, dice, alerts and clips are
// QueueWidgets: what they're asked to do waits its turn
// Saved with its kind first ("kind": "Wheel"), so it loads as the right one
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(MicBounceWidget), "MicBounce")]
[JsonDerivedType(typeof(WheelWidget), "Wheel")]
[JsonDerivedType(typeof(PlinkoWidget), "Plinko")]
[JsonDerivedType(typeof(DiceWidget), "Dice")]
[JsonDerivedType(typeof(AlertWidget), "Alert")]
[JsonDerivedType(typeof(ClipWidget), "Clip")]
[JsonDerivedType(typeof(ImagePartyWidget), "ImageParty")]
[JsonDerivedType(typeof(MeterWidget), "Meter")]
public abstract class WidgetModel : IDisposable
{
    // private



    private string _id;
    private string _name;
    private bool _isDisabled; // its own on / off (saved)
    private bool _isCanvasOff; // its canvas is off (told by its config)
    private bool _isHidden;
    private bool _isHiddenInEditor; // not shown on its canvas's stage (only the editor's: on stream it's as it was)
    private bool _isCollapsed;
    private readonly WidgetBox[] _boxes; // one per region



    // public



    [JsonIgnore] public string Id => _id;
    [JsonIgnore] public string Name => _name;
    [JsonIgnore] public bool IsDisabled => _isDisabled || _isCanvasOff; // off, by itself or its canvas: it doesn't run
    [JsonIgnore] public bool IsOwnDisabled => _isDisabled; // its own on / off button's
    [JsonIgnore] public bool IsHidden => _isHidden;
    [JsonIgnore] public bool IsHiddenInEditor => _isHiddenInEditor;
    [JsonIgnore] public bool IsCollapsed => _isCollapsed;
    [JsonIgnore] public abstract WidgetKind Kind { get; }
    [JsonIgnore] public WidgetBox Box => _boxes[0]; // where it is on its canvas (its first region)
    [JsonIgnore] public int RegionCount => _boxes.Length;



    // most widgets draw in one box; some in more than one place (a meter, and its alarm), each region its own box and its
    // own frame on the canvas, all shown and hidden together. Their names, "" for a widget with one
    [JsonIgnore] public virtual IReadOnlyList<string> RegionNames => OneRegion;
    private static readonly string[] OneRegion = [""];



    // how big a new one's box is (canvas pixels), or whether it fills its canvas (a region's, for one with more)
    [JsonIgnore] protected virtual (double Width, double Height, bool FillsCanvas) NewBox => (600, 600, false);
    protected virtual (double Width, double Height, bool FillsCanvas) NewBoxOf(int region) => NewBox;



    // json



    [JsonInclude] [JsonPropertyName("id")]
    private string JsonId
    {
        get => _id;
        set => _id = value;
    }

    [JsonInclude] [JsonPropertyName("name")]
    private string JsonName
    {
        get => _name;
        set => _name = value;
    }

    [JsonInclude] [JsonPropertyName("isDisabled")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private bool JsonIsDisabled
    {
        get => _isDisabled;
        set => _isDisabled = value;
    }

    [JsonInclude] [JsonPropertyName("isHidden")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private bool JsonIsHidden
    {
        get => _isHidden;
        set => _isHidden = value;
    }

    [JsonInclude] [JsonPropertyName("isHiddenInEditor")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private bool JsonIsHiddenInEditor
    {
        get => _isHiddenInEditor;
        set => _isHiddenInEditor = value;
    }

    [JsonInclude] [JsonPropertyName("isCollapsed")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private bool JsonIsCollapsed
    {
        get => _isCollapsed;
        set => _isCollapsed = value;
    }

    [JsonInclude] [JsonPropertyName("box")]
    private WidgetBox JsonBox
    {
        get => _boxes[0];
        set { if (value is { } box && box.Problem() == "") _boxes[0] = box.Tidied(); }
    }

    // the other regions' boxes, in order (a widget with one region has none)
    [JsonInclude] [JsonPropertyName("regionBoxes")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private WidgetBox[]? JsonRegionBoxes
    {
        get => _boxes.Length > 1 ? _boxes[1..] : null;
        set
        {
            for (var i = 0; value != null && i < value.Length && i + 1 < _boxes.Length; i++)
                if (value[i] is { } box && box.Problem() == "") _boxes[i + 1] = box.Tidied();
        }
    }



    // events



    public event Action? NameChanged;
    public event Action<bool>? IsDisabledChanged;
    public event Action<bool>? IsHiddenChanged;
    public event Action<bool>? IsHiddenInEditorChanged;
    public event Action<bool>? IsCollapsedChanged;
    public event Action? BoxChanged; // moved, resized, turned, filling its canvas or not (saved)
    public event Action? SettingsChanged; // something its page draws changed (its pages and preview draw it again)
    public event Action? Changed; // anything saved changed



    // constructor



    protected WidgetModel()
    {
        _id = Guid.NewGuid().ToString("N");
        _name = "";
        _isDisabled = false;
        _isHidden = false;
        _isCollapsed = false;
        _boxes = new WidgetBox[RegionNames.Count];
        for (var region = 0; region < _boxes.Length; region++)
        {
            var (width, height, fills) = NewBoxOf(region);
            _boxes[region] = new(0, 0, width, height, 0, fills);
        }
    }



    public static WidgetModel Create(WidgetKind kind, string name)
    {
        WidgetModel widget = kind switch
        {
            WidgetKind.Wheel => new WheelWidget(),
            WidgetKind.Plinko => new PlinkoWidget(),
            WidgetKind.Dice => new DiceWidget(),
            WidgetKind.Alert => new AlertWidget(),
            WidgetKind.Clip => new ClipWidget(),
            WidgetKind.ImageParty => new ImagePartyWidget(),
            WidgetKind.Meter => new MeterWidget(),
            _ => new MicBounceWidget(),
        };
        widget._name = name;
        return widget;
    }



    // a copy of a widget (pasted), the same way it's saved, under another id and name (null if it can't be read back)
    public static WidgetModel? CopyOf(WidgetModel widget, string name)
    {
        try
        {
            var copy = JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize(widget));
            if (copy == null) return null;

            copy._id = Guid.NewGuid().ToString("N");
            copy._name = name;
            return copy;
        }
        catch (JsonException)
        {
            return null;
        }
    }



    // how a kind is shown (its card in the widget list, a new widget's name)
    public static string KindTitle(WidgetKind kind) => kind switch
    {
        WidgetKind.MicBounce => "Mic Bounce",
        WidgetKind.ImageParty => "Bouncing Images",
        _ => kind.ToString(),
    };



    // public api (names are checked by the config, which knows the other widgets)



    internal void SetName(string name)
    {
        if (name == _name) return;

        _name = name;
        NameChanged?.Invoke();
        Changed?.Invoke();
    }



    // on / off: off, it doesn't run (an empty page, no sound or spins), its settings still change
    public void SetIsDisabled(bool isDisabled)
    {
        if (isDisabled == _isDisabled) return;

        var was = IsDisabled;
        _isDisabled = isDisabled;
        if (IsDisabled != was) OnDisabledChanged(IsDisabled);
        IsDisabledChanged?.Invoke(IsDisabled);
        SettingsChanged?.Invoke();
        Changed?.Invoke();
    }



    // shown / hidden on stream: hidden, its page draws nothing but it still runs
    public void SetIsHidden(bool isHidden)
    {
        if (isHidden == _isHidden) return;

        _isHidden = isHidden;
        IsHiddenChanged?.Invoke(isHidden);
        SettingsChanged?.Invoke();
        Changed?.Invoke();
    }



    // shown / hidden on its canvas's stage in the editor only (so what's behind it can be reached, or only the boxes
    // something is lined up with are shown); its page on stream doesn't change
    public void SetIsHiddenInEditor(bool isHidden)
    {
        if (isHidden == _isHiddenInEditor) return;

        _isHiddenInEditor = isHidden;
        IsHiddenInEditorChanged?.Invoke(isHidden);
        Changed?.Invoke();
    }



    // a region's box on its canvas (the config checks it against nothing else: a box may hang off its canvas)
    public WidgetBox BoxOf(int region) => _boxes[region];
    public bool TrySetBox(WidgetBox box) => TrySetBox(0, box);



    public bool TrySetBox(int region, WidgetBox box)
    {
        if (region < 0 || region >= _boxes.Length)
        {
            AppLog.WriteError($"can't place widget '{_name}', it has no region {region}");
            return false;
        }
        if (box.Problem() is { Length: > 0 } problem)
        {
            AppLog.WriteError($"can't place widget '{_name}', {problem}");
            return false;
        }

        var tidied = box.Tidied();
        if (tidied == _boxes[region]) return true;

        _boxes[region] = tidied;
        BoxChanged?.Invoke();
        Changed?.Invoke();
        return true;
    }



    // a region by its name (case ignored), -1: none
    public int RegionIndex(string name)
    {
        for (var i = 0; i < RegionNames.Count; i++)
            if (string.Equals(RegionNames[i], name.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }



    // the size its page is drawn at (its box's, or its canvas's while it fills it), told by its config when it changes
    internal void SetArea(double width, double height) => OnAreaChanged(width, height);



    // whether its canvas is off, told by its config (not saved: the canvas's)
    internal void SetIsCanvasOff(bool isOff)
    {
        if (isOff == _isCanvasOff) return;

        var was = IsDisabled;
        _isCanvasOff = isOff;
        if (IsDisabled == was) return;
        OnDisabledChanged(IsDisabled);
        IsDisabledChanged?.Invoke(IsDisabled);
        SettingsChanged?.Invoke();
    }



    // an undo put this in place of old (the same widget as it was saved earlier, not yet shown or listened to): what only
    // lives while the app runs carries on here
    internal virtual void TakeSessionFrom(WidgetModel old) { }



    public void SetIsCollapsed(bool isCollapsed)
    {
        if (isCollapsed == _isCollapsed) return;

        _isCollapsed = isCollapsed;
        IsCollapsedChanged?.Invoke(isCollapsed);
        Changed?.Invoke();
    }



    // protected



    // turned on or off (a queue ends what it had)
    protected virtual void OnDisabledChanged(bool isDisabled) { }



    // the size its page is drawn at changed (an image party bounces its items inside it)
    protected virtual void OnAreaChanged(double width, double height) { }



    // a setting changed: drawn again and saved
    protected void RaiseSettingsChanged()
    {
        SettingsChanged?.Invoke();
        Changed?.Invoke();
    }



    // drawn again, not saved (e.g. a wheel spun)
    protected void RaiseDrawChanged() => SettingsChanged?.Invoke();



    // disposal



    public virtual void Dispose() { }
}
