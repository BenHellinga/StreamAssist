using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Utilities;

namespace StreamAssist.Components.Widgets.Model;



// one image bouncing around an Image Party: its file (inside Assets/: an image or a gif), its width on the canvas and
// its speed (before the party's Size / Speed Multipliers; its height follows its shape), and how long it stays (its
// Lifetime in seconds of the party's own time, null: until it's removed). Items only live while the app runs
public sealed class PartyItem
{
    private double _size;
    private double _speed;

    public string Path { get; }
    public double Size => _size;
    public double Speed => _speed; // canvas pixels a second
    public double? Lifetime { get; }
    public double AddedAt { get; } // the party's time when it was added

    // an id for its page, its shape (height / width, 1 until known), where it is and which way it's going
    public int Id { get; internal set; }
    public double Aspect { get; internal set; } = 1;
    public bool IsPlaced { get; internal set; }
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double DirX { get; internal set; }
    public double DirY { get; internal set; }
    internal double LastBounceX { get; set; } = double.NegativeInfinity; // when it last hit a side wall, a corner is both close together
    internal double LastBounceY { get; set; } = double.NegativeInfinity;
    public int SideBounces { get; internal set; } // off the left / right walls
    public int TopBottomBounces { get; internal set; } // off the top / bottom walls

    public event Action? Changed; // its size or speed

    internal PartyItem(string path, double size, double speed, double? lifetime, double addedAt)
    {
        Path = path;
        _size = size;
        _speed = speed;
        Lifetime = lifetime;
        AddedAt = addedAt;
    }

    // seconds it has left at the party's time now, null: it stays
    public double? SecondsLeft(double now) => Lifetime is { } life ? Math.Max(0, AddedAt + life - now) : null;

    internal void SetSize(double size)
    {
        if (size == _size) return;
        _size = size;
        Changed?.Invoke();
    }

    internal void SetSpeed(double speed)
    {
        if (speed == _speed) return;
        _speed = speed;
        Changed?.Invoke();
    }
}



// an item as it's drawn: its id, file, where it is and how big (canvas pixels)
public readonly record struct PartyItemState(int Id, string Path, double X, double Y, double Width, double Height);



// images and gifs bouncing around a canvas like a DVD logo, each its own size and speed (both scaled by the party's
// multipliers) and each for its own time (or until it's removed), passing through each other. At Randomness 0 a bounce
// is a mirror (they can fall into loops); above it each bounce's angle is nudged at random, up to ±90° at 1, evenly
// enough that the sides get about as many bounces as the top and bottom. Hitting a corner (both walls close together)
// runs its When Corner Hit binding with {image}. Its settings and binding are saved; its items only live while the app
// runs, and its time (their lifetimes) only moves while it's on. The WidgetManager moves them (50 times a second) and
// learns their shapes, its pages draw them
public sealed class ImagePartyWidget : WidgetModel, IJsonOnDeserialized
{
    // constants



    public const double DefaultSize = 200;
    public const double DefaultSpeed = 200;
    public const double MaxSize = 4000;
    public const int MaxCanvas = 7680;
    public const double MaxSpeed = 5000;
    public const int MaxItems = 1000;
    private const double CornerSeconds = 0.05; // both walls hit within this is a corner



    // private



    private readonly List<PartyItem> _items;
    private int _canvasWidth;
    private int _canvasHeight;
    private double _speedMultiplier;
    private double _randomness;
    private double _sizeMultiplier;
    private BindableModel? _cornerBindable;
    private readonly Random _random;
    private double _time;
    private int _nextId;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.ImageParty;
    [JsonIgnore] public IReadOnlyList<PartyItem> Items => _items; // in the order they were added
    [JsonIgnore] public double Time => _time; // its own seconds (items' lifetimes count in it)
    [JsonIgnore] public int CanvasWidth => _canvasWidth;
    [JsonIgnore] public int CanvasHeight => _canvasHeight;
    [JsonIgnore] public double SpeedMultiplier => _speedMultiplier; // every item's speed times this
    [JsonIgnore] public double Randomness => _randomness; // 0 to 1
    [JsonIgnore] public double SizeMultiplier => _sizeMultiplier; // every item's size times this
    [JsonIgnore] public BindableModel? CornerBindable => _cornerBindable; // When Corner Hit



    // json



    [JsonInclude] [JsonPropertyName("canvasWidth")]
    private int JsonCanvasWidth
    {
        get => _canvasWidth;
        set => _canvasWidth = value is >= 100 and <= MaxCanvas ? value : 1920;
    }

    [JsonInclude] [JsonPropertyName("canvasHeight")]
    private int JsonCanvasHeight
    {
        get => _canvasHeight;
        set => _canvasHeight = value is >= 100 and <= MaxCanvas ? value : 1080;
    }

    [JsonInclude] [JsonPropertyName("speedMultiplier")]
    private double JsonSpeedMultiplier
    {
        get => _speedMultiplier;
        set => _speedMultiplier = value is >= 0 and <= 20 ? value : 1;
    }

    [JsonInclude] [JsonPropertyName("randomness")]
    private double JsonRandomness
    {
        get => _randomness;
        set => _randomness = Math.Clamp(value, 0, 1);
    }

    [JsonInclude] [JsonPropertyName("sizeMultiplier")]
    private double JsonSizeMultiplier
    {
        get => _sizeMultiplier;
        set => _sizeMultiplier = value is >= 0.05 and <= 20 ? value : 1;
    }

    [JsonInclude] [JsonPropertyName("whenCornerHit")]
    private BindableModel? JsonCornerBindable
    {
        get => _cornerBindable;
        set => _cornerBindable = value;
    }



    // events



    public event Action? ItemsChanged; // one was added, removed (or its time ran out) or changed
    public event Action? LiveChanged; // they moved (this session, many times a second)
    public event Action? CornerBindableChanged; // bound, unbound, or a different binding



    // constructor



    public ImagePartyWidget()
    {
        _items = [];
        _canvasWidth = 1920;
        _canvasHeight = 1080;
        _speedMultiplier = 1;
        _randomness = 0;
        _sizeMultiplier = 1;
        _cornerBindable = null;
        _random = new Random();
        _time = 0;
        _nextId = 0;
    }



    // public api: items



    // another one bouncing for that many seconds (null: until it's removed); the same file again is another copy.
    // False with an error for no file, a bad size, speed or time, or too many; false and no error (quietly nothing)
    // while it's off
    public bool TryAddItem(string path, double? seconds = null, double? size = null, double? speed = null) =>
        TryAddItems(path, [(seconds, size, speed)]);



    // a copy for each look: its own time (null: until removed), size and speed (null: the default)
    public bool TryAddItems(string path, IReadOnlyList<(double? Seconds, double? Size, double? Speed)> looks)
    {
        if (CheckItems(path, looks) is { Length: > 0 } error)
        {
            AppLog.WriteError($"can't add to image party '{Name}', {error}");
            return false;
        }
        if (IsDisabled) return false;

        foreach (var (seconds, size, speed) in looks)
        {
            var item = new PartyItem(path.Trim().Replace('\\', '/'), size ?? DefaultSize, speed ?? DefaultSpeed, seconds, _time) { Id = ++_nextId };
            item.Changed += OnItemChanged;
            _items.Add(item);
        }
        OnItemsChanged();
        return true;
    }



    // what's wrong with adding these ("" if nothing)
    public string CheckItems(string path, IReadOnlyList<(double? Seconds, double? Size, double? Speed)> looks)
    {
        var trimmed = path.Trim();
        if (trimmed == "") return "no file";
        if (looks.FirstOrDefault(l => l.Seconds is { } t && !(t > 0)).Seconds is { } life) return $"'{trimmed}' for {life} seconds, it's above 0 (or none: until removed)";
        if (looks.FirstOrDefault(l => l.Size is { } s && !(s is > 0 and <= MaxSize)).Size is { } size) return $"'{trimmed}' size {size} isn't above 0 and up to {MaxSize}";
        if (looks.FirstOrDefault(l => l.Speed is { } v && !(v is >= 0 and <= MaxSpeed)).Speed is { } speed) return $"'{trimmed}' speed {speed} isn't 0 to {MaxSpeed}";
        if (_items.Count + looks.Count > MaxItems) return $"it would have more than {MaxItems} items";
        return "";
    }



    // every copy of that file (case ignored)
    public bool TryRemoveItems(string path)
    {
        var wanted = path.Trim().Replace('\\', '/');
        var matches = _items.Where(i => string.Equals(i.Path, wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            AppLog.WriteError($"can't remove '{path.Trim()}' from image party '{Name}', it isn't in it");
            return false;
        }

        Remove(matches);
        return true;
    }



    // one item (its box's row)
    public void RemoveItem(PartyItem item) => Remove([item]);



    public void ClearItems() => Remove(_items.ToList());



    public bool TrySetItemSize(PartyItem item, double size)
    {
        if (!(size is > 0 and <= MaxSize))
        {
            AppLog.WriteError($"can't set an image party item's size to {size}, it's above 0 and up to {MaxSize}");
            return false;
        }

        item.SetSize(size);
        return true;
    }



    public bool TrySetItemSpeed(PartyItem item, double speed)
    {
        if (!(speed is >= 0 and <= MaxSpeed))
        {
            AppLog.WriteError($"can't set an image party item's speed to {speed}, it's 0 to {MaxSpeed}");
            return false;
        }

        item.SetSpeed(speed);
        return true;
    }



    // its shape (height / width), learned from its file or its page (a video's); a nonsense one is ignored
    public void SetItemAspect(int id, double aspect)
    {
        if (!(aspect is > 0.01 and < 100) || _items.FirstOrDefault(i => i.Id == id) is not { } item || Math.Abs(item.Aspect - aspect) < 1e-6) return;

        item.Aspect = aspect;
        Keep(item);
        RaiseDrawChanged();
    }



    // public api: settings



    public bool TrySetCanvas(int width, int height)
    {
        if (width is < 100 or > MaxCanvas || height is < 100 or > MaxCanvas)
        {
            AppLog.WriteError($"can't set image party canvas to {width} x {height}, each side is 100 to {MaxCanvas}");
            return false;
        }

        if (width == _canvasWidth && height == _canvasHeight) return true;
        _canvasWidth = width;
        _canvasHeight = height;
        foreach (var item in _items) Keep(item);
        RaiseSettingsChanged();
        return true;
    }



    public bool TrySetSpeedMultiplier(double multiplier) => TrySetNumber(multiplier, 0, 20, ref _speedMultiplier, "speed multiplier");
    public bool TrySetRandomness(double randomness) => TrySetNumber(randomness, 0, 1, ref _randomness, "randomness");
    public bool TrySetSizeMultiplier(double multiplier) => TrySetNumber(multiplier, 0.05, 20, ref _sizeMultiplier, "size multiplier");



    // public api: When Corner Hit



    public bool TryBindCorner(BindableModel bindable)
    {
        if (_cornerBindable != null)
        {
            AppLog.WriteError($"can't bind image party '{Name}''s When Corner Hit, already bound");
            return false;
        }

        _cornerBindable = bindable;
        bindable.Changed += OnCornerBindableChanged;
        bindable.AttachUnbindSelf(UnbindCorner);
        CornerBindableChanged?.Invoke();
        RaiseSettingsChanged();
        return true;
    }



    public void UnbindCorner()
    {
        if (_cornerBindable is not { } bindable) return;

        bindable.Changed -= OnCornerBindableChanged;
        bindable.AttachUnbindSelf(null);
        _cornerBindable = null;
        bindable.Dispose();
        CornerBindableChanged?.Invoke();
        RaiseSettingsChanged();
    }



    // public api: moving



    // moves them on by that much time (the WidgetManager, 50 times a second; the tests), and takes off the ones whose
    // time is up. Off, nothing moves (or runs out). Gives the items that hit a corner (their When Corner Hit has run)
    public List<PartyItem> Step(double seconds)
    {
        var corners = new List<PartyItem>();
        if (IsDisabled) return corners;

        _time += seconds;
        var expired = _items.Where(i => i.SecondsLeft(_time) == 0).ToList();
        if (expired.Count > 0) Remove(expired);

        foreach (var item in _items)
        {
            if (!item.IsPlaced) Place(item);
            var (w, h) = SizeOf(item);
            var speed = item.Speed * _speedMultiplier;
            item.X += item.DirX * speed * seconds;
            item.Y += item.DirY * speed * seconds;

            var hitX = Wall(item.X, w, _canvasWidth, out var x, out var awayX);
            var hitY = Wall(item.Y, h, _canvasHeight, out var y, out var awayY);
            item.X = x;
            item.Y = y;
            if (hitX) Bounce(item, horizontal: true, awayX);
            if (hitY) Bounce(item, horizontal: false, awayY);

            // both walls close together: a corner (once)
            if ((hitX || hitY) && Math.Abs(item.LastBounceX - item.LastBounceY) <= CornerSeconds)
            {
                item.LastBounceX = double.NegativeInfinity;
                item.LastBounceY = double.NegativeInfinity;
                corners.Add(item);
            }
        }

        LiveChanged?.Invoke();
        foreach (var item in corners)
            _cornerBindable?.TriggerOnce(new Dictionary<string, string> { ["image"] = item.Path });
        return corners;
    }



    // where everything is now (the page and the preview draw it)
    public List<PartyItemState> Frame() => _items.Select(i =>
    {
        var (w, h) = SizeOf(i);
        return new PartyItemState(i.Id, i.Path, i.X, i.Y, w, h);
    }).ToList();



    // helpers



    public (double Width, double Height) SizeOf(PartyItem item)
    {
        var w = item.Size * _sizeMultiplier;
        return (w, w * item.Aspect);
    }



    // somewhere random, going a random way that isn't nearly straight along an edge (picked with the canvas squashed to
    // a square, like a bounce, so a wide canvas doesn't start it heading for the long walls)
    private void Place(PartyItem item)
    {
        var (w, h) = SizeOf(item);
        item.X = _random.NextDouble() * Math.Max(0, _canvasWidth - w);
        item.Y = _random.NextDouble() * Math.Max(0, _canvasHeight - h);
        var angle = (20 + _random.NextDouble() * 50) * Math.PI / 180 + _random.Next(4) * Math.PI / 2;
        var (dx, dy) = (Math.Cos(angle) * Math.Max(1, _canvasWidth - w), Math.Sin(angle) * Math.Max(1, _canvasHeight - h));
        var length = Math.Sqrt(dx * dx + dy * dy);
        item.DirX = dx / length;
        item.DirY = dy / length;
        item.IsPlaced = true;
    }



    // kept inside the canvas (after it or the item changed size)
    private void Keep(PartyItem item)
    {
        var (w, h) = SizeOf(item);
        item.X = Math.Clamp(item.X, 0, Math.Max(0, _canvasWidth - w));
        item.Y = Math.Clamp(item.Y, 0, Math.Max(0, _canvasHeight - h));
    }



    // past a wall along one axis: put back inside (mirrored), with which way is away from it (+1 off the low wall)
    private static bool Wall(double at, double size, double room, out double inside, out int away)
    {
        var max = Math.Max(0, room - size);
        away = 0;
        inside = at;
        if (at < 0)
        {
            inside = Math.Min(max, -at);
            away = 1;
        }
        else if (at > max)
        {
            inside = Math.Max(0, 2 * max - at);
            away = -1;
        }
        return away != 0;
    }



    // the mirror bounce, its angle off the wall nudged by up to ±90° × the randomness (folded back short of skimming the
    // wall); always heading away from it. Worked out with the canvas squashed to a square (the room the item has to move
    // in, each way): there all four walls are alike, so a wide canvas doesn't get more bounces off its long walls. The
    // nudge is around the mirror angle, not towards straight off the wall, so bounces don't drift into ping-ponging
    private void Bounce(PartyItem item, bool horizontal, int away)
    {
        var (w, h) = SizeOf(item);
        var (sx, sy) = (Math.Max(1, _canvasWidth - w), Math.Max(1, _canvasHeight - h));

        // the mirrored direction in the square, as an angle from straight off the wall
        var (ux, uy) = (item.DirX / sx, item.DirY / sy);
        var (normal, along) = horizontal ? (Math.Abs(ux), uy) : (Math.Abs(uy), ux);
        var angle = Math.Atan2(along, normal);

        const double limit = 85 * Math.PI / 180;
        angle += (_random.NextDouble() - 0.5) * Math.PI * _randomness;
        while (Math.Abs(angle) > limit) angle = Math.Sign(angle) * 2 * limit - angle;

        // back to the canvas
        (ux, uy) = horizontal ? (Math.Cos(angle) * away, Math.Sin(angle)) : (Math.Sin(angle), Math.Cos(angle) * away);
        var (dx, dy) = (ux * sx, uy * sy);
        var length = Math.Sqrt(dx * dx + dy * dy);

        item.DirX = dx / length;
        item.DirY = dy / length;
        if (horizontal)
        {
            item.LastBounceX = _time;
            item.SideBounces++;
        }
        else
        {
            item.LastBounceY = _time;
            item.TopBottomBounces++;
        }
    }



    private bool TrySetNumber(double value, double min, double max, ref double field, string what)
    {
        if (!(value >= min && value <= max))
        {
            AppLog.WriteError($"can't set image party {what} to {value}, it's {min} to {max}");
            return false;
        }

        if (value != field)
        {
            field = value;
            foreach (var item in _items) Keep(item);
            RaiseSettingsChanged();
        }
        return true;
    }



    private void Remove(IReadOnlyList<PartyItem> items)
    {
        if (items.Count == 0) return;
        foreach (var item in items)
        {
            item.Changed -= OnItemChanged;
            _items.Remove(item);
        }
        OnItemsChanged();
    }



    // model callbacks



    // what its pages draw changed (not saved: items only live while the app runs)
    private void OnItemsChanged()
    {
        ItemsChanged?.Invoke();
        RaiseDrawChanged();
    }



    private void OnItemChanged()
    {
        foreach (var item in _items) Keep(item);
        OnItemsChanged();
    }



    private void OnCornerBindableChanged() => RaiseSettingsChanged();



    // loaded: its binding can remove itself
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (_cornerBindable is { } bindable)
        {
            bindable.Changed += OnCornerBindableChanged;
            bindable.AttachUnbindSelf(UnbindCorner);
        }
    }



    // disposal



    public override void Dispose()
    {
        if (_cornerBindable is { } bindable)
        {
            bindable.Changed -= OnCornerBindableChanged;
            bindable.Dispose();
        }
        foreach (var item in _items) item.Changed -= OnItemChanged;
        _items.Clear();
    }
}
