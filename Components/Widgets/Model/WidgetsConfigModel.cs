using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Components.Widgets.Model;



// one config of the Widgets tab: its canvases (each a browser source in OBS), each with its widgets. Canvas names are
// unique (case ignored, they're in their addresses), and so are widget names across all the canvases (blocks and
// scripts find widgets by name). A new config starts with one canvas, Main
public sealed class WidgetsConfigModel : INamedConfig, IJsonOnDeserialized
{
    // constants



    public const string FirstCanvasName = "Main";



    // private



    private string _name;
    private readonly List<CanvasModel> _canvases;



    // public



    [JsonIgnore] public string Name => _name;
    [JsonIgnore] public IReadOnlyList<CanvasModel> Canvases => _canvases;
    [JsonIgnore] public IReadOnlyList<WidgetModel> Widgets => [.. _canvases.SelectMany(c => c.Widgets)]; // every canvas's, in order



    // json



    [JsonInclude] [JsonPropertyName("name")]
    private string JsonName
    {
        get => _name;
        set => _name = value;
    }

    [JsonInclude] [JsonPropertyName("canvases")]
    private List<CanvasModel> JsonCanvases
    {
        get => _canvases;
        set
        {
            _canvases.Clear();
            _canvases.AddRange(value);
        }
    }



    // events



    public event Action? Changed; // anything saved changed
    public event Action<WidgetModel>? WidgetAdded; // added or pasted (not moved between canvases: it's the same widget)
    public event Action<WidgetModel>? WidgetRemoved; // after it's taken out, before it's disposed
    public event Action<CanvasModel, int>? CanvasAdded;
    public event Action<CanvasModel>? CanvasRemoved; // after its widgets were removed
    public event Action? LayoutChanged; // something a canvas's page lays its frames out by (a box, a canvas's size or name, its widgets)



    // constructor



    public WidgetsConfigModel()
    {
        _name = "";
        _canvases = [];
    }



    // a brand new config: one canvas, Main
    public static WidgetsConfigModel CreateEmpty()
    {
        var config = new WidgetsConfigModel();
        config.AddCanvas(new(FirstCanvasName, CanvasModel.DefaultWidth, CanvasModel.DefaultHeight), 0);
        return config;
    }



    // loading: canvas names, then widget names made unique, then everything is listened to
    public void OnDeserialized()
    {
        var canvasNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var canvas in _canvases)
        {
            var name = canvas.Name == "" ? FirstCanvasName : canvas.Name;
            var unique = name;
            for (var n = 2; !canvasNames.Add(unique); n++) unique = $"{name} {n}";
            canvas.SetName(unique);
        }

        var widgetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var canvas in _canvases)
        {
            foreach (var widget in canvas.Widgets)
            {
                var name = widget.Name.Trim() == "" ? WidgetModel.KindTitle(widget.Kind) : widget.Name.Trim();
                var unique = name;
                for (var n = 2; !widgetNames.Add(unique); n++) unique = $"{name} {n}";
                widget.SetName(unique);
                Listen(widget);
                widget.SetArea(canvas.RectOf(widget).Width, canvas.RectOf(widget).Height);
                widget.SetIsCanvasOff(canvas.IsDisabled);
            }
            ListenToCanvas(canvas);
        }
    }



    // public api: finding



    public void SetName(string name) => _name = name;



    public WidgetModel? FindWidget(string name) =>
        _canvases.SelectMany(c => c.Widgets).FirstOrDefault(w => string.Equals(w.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));



    public WidgetModel? FindWidgetById(string id) => _canvases.SelectMany(c => c.Widgets).FirstOrDefault(w => w.Id == id);



    public CanvasModel? FindCanvas(string name) =>
        _canvases.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));



    public CanvasModel? CanvasOf(WidgetModel widget) => _canvases.FirstOrDefault(c => c.Widgets.Contains(widget));



    // public api: canvases



    // a new canvas at the end, the same size as the last one (a fresh config's: 1920 x 1080)
    public bool TryAddCanvas(string name, out CanvasModel canvas)
    {
        canvas = null!;
        var trimmed = name.Trim();
        if (CanvasNameProblem(trimmed, null) is { Length: > 0 } problem)
        {
            AppLog.WriteError($"can't add canvas, {problem}");
            return false;
        }

        var last = _canvases.LastOrDefault();
        canvas = new CanvasModel(trimmed, last?.Width ?? CanvasModel.DefaultWidth, last?.Height ?? CanvasModel.DefaultHeight);
        AddCanvas(canvas, _canvases.Count);
        return true;
    }



    public bool TryRenameCanvas(CanvasModel canvas, string name)
    {
        var trimmed = name.Trim();
        if (!_canvases.Contains(canvas))
        {
            AppLog.WriteError($"can't rename canvas '{canvas.Name}', not found");
            return false;
        }

        if (trimmed == canvas.Name) return true;
        if (CanvasNameProblem(trimmed, canvas) is { Length: > 0 } problem)
        {
            AppLog.WriteError($"can't rename canvas '{canvas.Name}', {problem}");
            return false;
        }

        canvas.SetName(trimmed);
        return true;
    }



    // its size in pixels: the size its browser source in OBS is set to
    public bool TrySetCanvasSize(CanvasModel canvas, int width, int height)
    {
        if (!_canvases.Contains(canvas))
        {
            AppLog.WriteError($"can't resize canvas '{canvas.Name}', not found");
            return false;
        }

        if (width is < CanvasModel.MinSize or > CanvasModel.MaxSize || height is < CanvasModel.MinSize or > CanvasModel.MaxSize)
        {
            AppLog.WriteError($"can't make canvas '{canvas.Name}' {width} x {height}, each side is {CanvasModel.MinSize} to {CanvasModel.MaxSize}");
            return false;
        }

        canvas.SetSize(width, height);
        return true;
    }



    // with its widgets
    public bool TryRemoveCanvas(CanvasModel canvas)
    {
        if (!_canvases.Contains(canvas))
        {
            AppLog.WriteError($"can't remove canvas '{canvas.Name}', not found");
            return false;
        }

        foreach (var widget in canvas.Widgets.ToList()) TryRemoveWidget(widget);
        _canvases.Remove(canvas);
        ForgetCanvas(canvas);
        CanvasRemoved?.Invoke(canvas);
        LayoutChanged?.Invoke();
        Changed?.Invoke();
        return true;
    }



    // public api: widgets



    // a new widget of that kind on a canvas at index (the end if it's past it; 0 is the front), named after its kind
    // ("Wheel", then "Wheel 2", ...), each region in the middle of the canvas
    public bool TryAddWidget(CanvasModel canvas, WidgetKind kind, int index, out WidgetModel widget)
    {
        widget = null!;
        if (!_canvases.Contains(canvas))
        {
            AppLog.WriteError($"can't add widget to canvas '{canvas.Name}', not found");
            return false;
        }

        widget = WidgetModel.Create(kind, NewName(WidgetModel.KindTitle(kind)));
        for (var region = 0; region < widget.RegionCount; region++)
            widget.TrySetBox(region, widget.BoxOf(region).CentredOn(canvas.Width / 2.0, canvas.Height / 2.0));
        Insert(canvas, widget, index);
        return true;
    }



    // on the first canvas (scripts and tests; the tab always says which)
    public bool TryAddWidget(WidgetKind kind, int index, out WidgetModel widget)
    {
        widget = null!;
        if (_canvases.FirstOrDefault() is not { } canvas)
        {
            AppLog.WriteError($"can't add widget, config '{_name}' has no canvas");
            return false;
        }
        return TryAddWidget(canvas, kind, index, out widget);
    }



    // a copied widget pasted on a canvas at index: its own name if that's free, otherwise a numbered one ("Wheel 2"),
    // in the same box
    public bool TryPasteWidget(CanvasModel canvas, WidgetModel copied, int index)
    {
        if (!_canvases.Contains(canvas))
        {
            AppLog.WriteError($"can't paste widget '{copied.Name}', canvas '{canvas.Name}' not found");
            return false;
        }

        var name = FindWidget(copied.Name) == null ? copied.Name : NewName(copied.Name);
        if (WidgetModel.CopyOf(copied, name) is not { } copy)
        {
            AppLog.WriteError($"can't paste widget '{copied.Name}'");
            return false;
        }

        Insert(canvas, copy, index);
        return true;
    }



    public bool TryRenameWidget(WidgetModel widget, string name)
    {
        var trimmed = name.Trim();
        if (CanvasOf(widget) == null)
        {
            AppLog.WriteError($"can't rename widget '{widget.Name}', not found");
            return false;
        }

        if (trimmed == widget.Name) return true;

        if (trimmed == "")
        {
            AppLog.WriteError("widget needs a name");
            return false;
        }

        if (FindWidget(trimmed) is { } other && other != widget)
        {
            AppLog.WriteError($"widget '{trimmed}' already exists");
            return false;
        }

        widget.SetName(trimmed);
        return true;
    }



    // to a canvas (its own, or another), just before the widget now at index there (the end if it's past it). It keeps
    // everything; moved to another canvas, its box is brought back on if it would be off it
    public bool TryMoveWidget(WidgetModel widget, CanvasModel canvas, int index)
    {
        var from = CanvasOf(widget);
        if (from == null || !_canvases.Contains(canvas))
        {
            AppLog.WriteError($"can't move widget '{widget.Name}', {(from == null ? "it" : $"canvas '{canvas.Name}'")} not found");
            return false;
        }

        if (from == canvas)
        {
            canvas.Move(widget, index);
            return true;
        }

        from.TakeOut(widget);
        for (var region = 0; region < widget.RegionCount; region++) widget.TrySetBox(region, OnCanvas(widget.BoxOf(region), canvas));
        canvas.Insert(widget, index);
        UpdateArea(widget);
        return true;
    }



    public bool TryRemoveWidget(WidgetModel widget)
    {
        if (CanvasOf(widget) is not { } canvas)
        {
            AppLog.WriteError($"can't remove widget '{widget.Name}', not found");
            return false;
        }

        canvas.TakeOut(widget);
        Forget(widget);
        WidgetRemoved?.Invoke(widget);
        widget.Dispose(); // after the views let go of it
        return true;
    }



    public string NewName(string title)
    {
        var name = title;
        for (var n = 2; FindWidget(name) != null; n++) name = $"{title} {n}";
        return name;
    }



    // helpers



    private string CanvasNameProblem(string name, CanvasModel? renaming)
    {
        if (name == "") return "it needs a name";
        if (name.Contains('/') || name.Contains('?') || name.Contains('#')) return $"'{name}' has / ? or # in it (its address can't)";
        if (FindCanvas(name) is { } other && other != renaming) return $"canvas '{name}' already exists";
        return "";
    }



    // a box moved onto a canvas: as it was, or pulled back so at least part of it shows
    private static WidgetBox OnCanvas(WidgetBox box, CanvasModel canvas)
    {
        var x = Math.Clamp(box.X, -box.Width / 2, canvas.Width - box.Width / 2);
        var y = Math.Clamp(box.Y, -box.Height / 2, canvas.Height - box.Height / 2);
        return box with { X = x, Y = y };
    }



    private void AddCanvas(CanvasModel canvas, int index)
    {
        _canvases.Insert(Math.Clamp(index, 0, _canvases.Count), canvas);
        ListenToCanvas(canvas);
        CanvasAdded?.Invoke(canvas, _canvases.IndexOf(canvas));
        LayoutChanged?.Invoke();
        Changed?.Invoke();
    }



    private void Insert(CanvasModel canvas, WidgetModel widget, int index)
    {
        Listen(widget);
        canvas.Insert(widget, index);
        UpdateArea(widget);
        WidgetAdded?.Invoke(widget);
    }



    // the size its page is drawn at (its box's, or its canvas's while it fills it), and whether its canvas is off
    private void UpdateArea(WidgetModel widget)
    {
        if (CanvasOf(widget) is not { } canvas) return;
        var rect = canvas.RectOf(widget);
        widget.SetArea(rect.Width, rect.Height);
        widget.SetIsCanvasOff(canvas.IsDisabled);
    }



    private void Listen(WidgetModel widget)
    {
        widget.Changed += OnWidgetChanged;
        widget.BoxChanged += OnWidgetBoxChanged;
    }



    private void Forget(WidgetModel widget)
    {
        widget.Changed -= OnWidgetChanged;
        widget.BoxChanged -= OnWidgetBoxChanged;
    }



    private void ListenToCanvas(CanvasModel canvas)
    {
        canvas.Changed += OnCanvasChanged;
        canvas.LayoutChanged += OnCanvasLayoutChanged;
        canvas.SizeChanged += OnCanvasSizeChanged;
        canvas.IsDisabledChanged += OnCanvasIsDisabledChanged;
    }



    private void ForgetCanvas(CanvasModel canvas)
    {
        canvas.Changed -= OnCanvasChanged;
        canvas.LayoutChanged -= OnCanvasLayoutChanged;
        canvas.SizeChanged -= OnCanvasSizeChanged;
        canvas.IsDisabledChanged -= OnCanvasIsDisabledChanged;
    }



    private void OnWidgetChanged() => Changed?.Invoke();



    // the events don't say which widget, so every one's area is told again (cheap: a few numbers each)
    private void OnWidgetBoxChanged()
    {
        foreach (var widget in Widgets) UpdateArea(widget);
        LayoutChanged?.Invoke();
    }



    private void OnCanvasChanged() => Changed?.Invoke();



    private void OnCanvasLayoutChanged() => LayoutChanged?.Invoke();



    // a canvas turned off or on: its widgets with it (the event doesn't say which canvas, so each widget is told again)
    private void OnCanvasIsDisabledChanged(bool _)
    {
        foreach (var canvas in _canvases)
            foreach (var widget in canvas.Widgets) widget.SetIsCanvasOff(canvas.IsDisabled);
    }



    // the widgets filling a canvas fill it at its new size
    private void OnCanvasSizeChanged()
    {
        foreach (var widget in Widgets.Where(w => w.Box.FillsCanvas)) UpdateArea(widget);
    }



    // disposal



    // an undo is putting this in place of old: each widget that's still here (by id) keeps what only lives while the app
    // runs (a meter's level, a party's images). What was running in a queue ends, as a config switch ends it
    public void TakeSessionStateFrom(INamedConfig old)
    {
        if (old is not WidgetsConfigModel previous) return;
        foreach (var widget in Widgets)
            if (previous.FindWidgetById(widget.Id) is { } was && was.Kind == widget.Kind) widget.TakeSessionFrom(was);
    }



    public void Dispose()
    {
        foreach (var canvas in _canvases)
        {
            ForgetCanvas(canvas);
            foreach (var widget in canvas.Widgets)
            {
                Forget(widget);
                widget.Dispose();
            }
        }
    }
}
