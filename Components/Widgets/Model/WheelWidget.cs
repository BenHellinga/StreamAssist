using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Model;



// a slice of the wheel as it's drawn: its option (Text, what it wins), what's written on it (Shown: its label, or its
// text without one) and where it starts and ends, in degrees clockwise from the top
public sealed record WheelSlice(string Text, string Color, double Start, double End, string Label = "")
{
    public string Shown => Label == "" ? Text : Label;
}



// a spin's motion, decided when its turn comes: the winner, and the wheel's rotation going from From to To degrees over
// Length of its run's clock (so it waits while the wheel is paused), slowing down as it goes (Ease). The slices are the
// spin's own, so changing the options mid-spin doesn't change it
public sealed record SpinMotion(IReadOnlyList<WheelSlice> Slices, int WinnerIndex, double From, double To, TimeSpan Length)
{
    public string Winner => Slices[WinnerIndex].Text;

    public double RotationAt(TimeSpan elapsed) =>
        elapsed >= Length ? To : From + (To - From) * WheelWidget.Ease(elapsed.TotalSeconds / Length.TotalSeconds);
}



// what a spin changes on its wheel before it's queued (null: as it is): these become the box's settings
public sealed record WheelChanges(
    IReadOnlyList<WidgetOptionData>? Options = null, double? SpinSeconds = null, double? ShowSeconds = null, string? TickSound = null,
    string? WinSound = null, double? TickVolume = null, double? WinVolume = null, string? OutputDevice = null);



// one queued spin: the wheel's slices and settings as they were when it was queued. Once its turn comes it gets its
// Motion (the winner picked then, by weight), spins, lands (Landed: the winner shows for ShowSeconds), then it's done
public sealed class WheelRun(string label, IReadOnlyList<WheelSlice> slices, double spinSeconds, double showSeconds,
    (string Path, double Volume) tick, (string Path, double Volume) win, string outputDevice) : WidgetRun(label)
{
    public IReadOnlyList<WheelSlice> Slices { get; } = slices;
    public double SpinSeconds { get; } = spinSeconds;
    public double ShowSeconds { get; } = showSeconds;
    public (string Path, double Volume) Tick { get; } = tick;
    public (string Path, double Volume) Win { get; } = win;
    public string OutputDevice { get; } = outputDevice;
    public SpinMotion? Motion { get; internal set; }
    public bool Landed { get; internal set; }
    public TimeSpan ShownFor => Landed ? Elapsed - TimeSpan.FromSeconds(SpinSeconds) : TimeSpan.Zero; // its winner, so far
    public string Winner => Landed && Motion != null ? Motion.Winner : "";
}



// a wheel of options that spins and lands on one, picked at random by weight when the spin's turn comes: fast at first,
// slowing to a stop, ticking as each slice passes the pointer at the top, then the winner shows in front of the darkened
// wheel for its Winner Time. Spins are queued (its box's Add to Queue, a script, the Spin Wheel block), each with the options
// and settings it was queued with (a script's changes become the wheel's own). Its options and settings are saved; its
// rotation and queue only while the app runs. The WidgetManager times the running spin (sounds, Land, then Finish),
// its pages draw it
public sealed class WheelWidget : QueueWidget
{
    // constants



    public const double MaxWeight = WidgetOptionList.MaxWeight;
    public const double MaxSeconds = 60;

    public static IReadOnlyList<string> Palette => WidgetOptionList.Palette; // the colours new options get in turn



    // private



    private readonly WidgetOptionList _options;
    private double _spinSeconds;
    private double _showSeconds;
    private string _tickSound;
    private string _winSound;
    private double _tickVolume;
    private double _winVolume;
    private string _outputDevice;
    private double _rotation; // where it rests, this session
    private string _lastWinner;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.Wheel;
    [JsonIgnore] public WidgetOptionList OptionList => _options; // its box's rows
    [JsonIgnore] public IReadOnlyList<WidgetOption> Options => _options.Items; // the empty last row included
    [JsonIgnore] public IReadOnlyList<WidgetOption> FilledOptions => _options.Filled;
    [JsonIgnore] public double SpinSeconds => _spinSeconds;
    [JsonIgnore] public double ShowSeconds => _showSeconds; // how long the winner shows once it stops
    [JsonIgnore] public string TickSound => _tickSound; // inside Assets/, empty: the built-in tick
    [JsonIgnore] public string WinSound => _winSound; // empty: the built-in chime
    [JsonIgnore] public double TickVolume => _tickVolume; // 0 to 1, 0 = no sound
    [JsonIgnore] public double WinVolume => _winVolume;
    [JsonIgnore] public string OutputDevice => _outputDevice;
    [JsonIgnore] public double Rotation => _rotation;
    [JsonIgnore] public WheelRun? Spinning => Current as WheelRun; // spinning or showing its winner
    [JsonIgnore] public SpinMotion? Spin => Spinning is { Landed: false, Motion: { } motion } ? motion : null; // null unless it's turning
    [JsonIgnore] public bool IsSpinning => Spin != null;
    [JsonIgnore] public string LastWinner => _lastWinner; // empty until it has spun this session



    // json



    [JsonInclude] [JsonPropertyName("options")]
    private List<WidgetOptionData> JsonOptions
    {
        get => _options.GetData();
        set => _options.LoadData(value);
    }

    [JsonInclude] [JsonPropertyName("spinSeconds")]
    private double JsonSpinSeconds
    {
        get => _spinSeconds;
        set => _spinSeconds = value is >= 1 and <= MaxSeconds ? value : 6;
    }

    [JsonInclude] [JsonPropertyName("showSeconds")]
    private double JsonShowSeconds
    {
        get => _showSeconds;
        set => _showSeconds = value is >= 0 and <= MaxSeconds ? value : 4;
    }

    [JsonInclude] [JsonPropertyName("tickSound")]
    private string JsonTickSound
    {
        get => _tickSound;
        set => _tickSound = value ?? "";
    }

    [JsonInclude] [JsonPropertyName("winSound")]
    private string JsonWinSound
    {
        get => _winSound;
        set => _winSound = value ?? "";
    }

    [JsonInclude] [JsonPropertyName("tickVolume")]
    private double JsonTickVolume
    {
        get => _tickVolume;
        set => _tickVolume = Math.Clamp(value, 0, 1);
    }

    [JsonInclude] [JsonPropertyName("winVolume")]
    private double JsonWinVolume
    {
        get => _winVolume;
        set => _winVolume = Math.Clamp(value, 0, 1);
    }

    [JsonInclude] [JsonPropertyName("outputDevice")]
    private string JsonOutputDevice
    {
        get => _outputDevice;
        set => _outputDevice = value ?? "Default";
    }



    // events



    public event Action? OptionsChanged; // one was added, removed, moved or changed (saved)
    public event Action? SpinStarted;
    public event Action? SpinFinished; // it stopped, its winner shows



    // constructor



    public WheelWidget()
    {
        _options = new("wheel option", "wheel", () => Name);
        _options.Changed += OnOptionsChanged;
        _spinSeconds = 6;
        _showSeconds = 4;
        _tickSound = "";
        _winSound = "";
        _tickVolume = 0.5;
        _winVolume = 0.5;
        _outputDevice = "Default";
        _rotation = 0;
        _lastWinner = "";
    }



    // public api: options (also while the wheel is off; see WidgetOptionList)



    public bool TryAddOption(string text, double weight = 1, string color = "") => _options.TryAdd(text, weight, color);
    public bool TryRemoveOption(string text) => _options.TryRemove(text);
    public void ClearOptions() => _options.Clear();
    public bool TrySetOptionWeight(WidgetOption option, double weight) => _options.TrySetWeight(option, weight);
    public bool TrySetOptionColor(WidgetOption option, string color) => _options.TrySetColor(option, color);
    public void SetOptionText(WidgetOption option, string text) => _options.SetText(option, text);
    public WidgetOption? FindOption(string text) => _options.Find(text);



    // public api: settings



    public bool TrySetSpinSeconds(double seconds) => TrySetSeconds(seconds, 1, ref _spinSeconds, "spin time");
    public bool TrySetShowSeconds(double seconds) => TrySetSeconds(seconds, 0, ref _showSeconds, "winner time");



    public void SetTickSound(string path) => SetText(ref _tickSound, path.Trim());
    public void SetWinSound(string path) => SetText(ref _winSound, path.Trim());
    public void SetOutputDevice(string device) => SetText(ref _outputDevice, device.Trim() == "" ? "Default" : device.Trim());



    public bool TrySetTickVolume(double volume) => TrySetVolume(volume, ref _tickVolume, "tick");
    public bool TrySetWinVolume(double volume) => TrySetVolume(volume, ref _winVolume, "win");



    // public api: spinning



    // queues a spin, its changes (checked first, all or nothing) made the wheel's own, then the wheel as it is now. Null
    // with an error for a bad change or no options; null and no error (quietly nothing) while it's off
    public WheelRun? TryQueueSpin(WheelChanges? changes, string label, out string error, Action? whenStarts = null, Action<RunOutcome>? whenEnds = null)
    {
        error = "";
        if (IsDisabled) return null;

        if (changes != null)
        {
            error = Check(changes);
            if (error != "") return null;
            Apply(changes);
        }

        var slices = Slices(FilledOptions);
        if (slices.Count == 0)
        {
            error = $"wheel '{Name}' has no options";
            return null;
        }

        var run = new WheelRun(label, slices, _spinSeconds, _showSeconds, (_tickSound, _tickVolume), (_winSound, _winVolume), _outputDevice)
            { WhenStarts = whenStarts, WhenEnds = whenEnds };
        return TryQueue(run) ? run : null;
    }



    // the running spin has stopped (the WidgetManager, once its time is up): it rests there, showing its winner until
    // the WidgetManager finishes it after its Winner Time
    public void Land(WheelRun run)
    {
        if (run != Current || run.Landed || run.Motion is not { } motion) return;

        run.Landed = true;
        _rotation = Mod(motion.To, 360);
        _lastWinner = motion.Winner;
        SpinFinished?.Invoke();
        RaiseDrawChanged();
    }



    // its turn: the winner picked by weight (a slice is as wide as its weight), landing somewhere inside its slice (not
    // on its edge) after a few whole turns
    protected override void OnRunStarting(WidgetRun started)
    {
        if (started is not WheelRun run) return;

        var slices = run.Slices;
        var pick = Random.Shared.NextDouble() * 360;
        var winner = slices.Count - 1;
        for (var i = 0; i < slices.Count; i++)
            if (pick < slices[i].End)
            {
                winner = i;
                break;
            }

        var slice = slices[winner];
        var landing = slice.Start + (slice.End - slice.Start) * (0.15 + 0.7 * Random.Shared.NextDouble());
        var turns = Math.Max(3, Math.Round(run.SpinSeconds * 1.2));
        var to = _rotation + turns * 360 + Mod(-landing - _rotation, 360);
        run.Motion = new(slices, winner, _rotation, to, TimeSpan.FromSeconds(run.SpinSeconds));
        SpinStarted?.Invoke();
    }



    // skipped mid-spin: it rests where it was going to (no winner)
    protected override void OnRunEnding(WidgetRun ended, RunOutcome outcome)
    {
        if (ended is WheelRun { Landed: false, Motion: { } motion }) _rotation = Mod(motion.To, 360);
    }



    // helpers: the wheel's geometry (the same maths its pages use)



    // the slices in order, clockwise from the top, each as wide as its share of the weights
    public static List<WheelSlice> Slices(IReadOnlyList<WidgetOption> options)
    {
        var total = options.Sum(o => o.Weight);
        var slices = new List<WheelSlice>();
        if (total <= 0) return slices;

        var start = 0.0;
        foreach (var option in options)
        {
            var end = start + option.Weight / total * 360;
            slices.Add(new(option.Text, option.Color, start, end, option.Label));
            start = end;
        }
        return slices;
    }



    // fast at first, slowing to a stop: 1 - (1 - x)^4
    public static double Ease(double x) => 1 - Math.Pow(1 - Math.Clamp(x, 0, 1), 4);



    // when, into a spin, each slice edge passes the pointer (the ticks), at most one every minGap
    public static List<TimeSpan> TickTimes(SpinMotion spin, TimeSpan minGap)
    {
        var times = new List<TimeSpan>();
        var edges = spin.Slices.Select(s => s.Start).ToList();
        TimeSpan? last = null;

        // the pointer is at -rotation: an edge e passes it when the rotation reaches -e (mod 360)
        var crossings = new List<double>();
        foreach (var edge in edges)
        {
            var first = spin.From + Mod(-edge - spin.From, 360);
            if (first <= spin.From) first += 360;
            for (var at = first; at <= spin.To; at += 360) crossings.Add(at);
        }

        foreach (var at in crossings.Order())
        {
            // the rotation is From + (To - From) * (1 - (1 - x)^4): solved for x
            var progress = (at - spin.From) / (spin.To - spin.From);
            var x = 1 - Math.Pow(1 - Math.Clamp(progress, 0, 1), 0.25);
            var time = TimeSpan.FromSeconds(x * spin.Length.TotalSeconds);
            if (last is { } previous && time - previous < minGap) continue;
            times.Add(time);
            last = time;
        }
        return times;
    }



    public static double Mod(double value, double by) => ((value % by) + by) % by;



    // what's wrong with a spin's changes ("" if nothing)
    private string Check(WheelChanges changes)
    {
        if (changes.Options is { } options && WidgetOptionList.Check(options, "wheel option") is { Length: > 0 } bad) return bad;
        if (changes.SpinSeconds is { } spin && !(spin >= 1 && spin <= MaxSeconds)) return $"spin time {spin} isn't 1 to {MaxSeconds} seconds";
        if (changes.ShowSeconds is { } show && !(show >= 0 && show <= MaxSeconds)) return $"winner time {show} isn't 0 to {MaxSeconds} seconds";
        if (changes.TickVolume is { } tick && !(tick is >= 0 and <= 1)) return $"tick volume {tick} isn't 0 to 1";
        if (changes.WinVolume is { } win && !(win is >= 0 and <= 1)) return $"win volume {win} isn't 0 to 1";
        return "";
    }



    private void Apply(WheelChanges changes)
    {
        if (changes.Options is { } options) _options.Replace(options);
        if (changes.SpinSeconds is { } spin) TrySetSpinSeconds(spin);
        if (changes.ShowSeconds is { } show) TrySetShowSeconds(show);
        if (changes.TickSound is { } tickSound) SetTickSound(tickSound);
        if (changes.WinSound is { } winSound) SetWinSound(winSound);
        if (changes.TickVolume is { } tick) TrySetTickVolume(tick);
        if (changes.WinVolume is { } win) TrySetWinVolume(win);
        if (changes.OutputDevice is { } device) SetOutputDevice(device);
    }



    private bool TrySetSeconds(double seconds, double min, ref double field, string what)
    {
        if (!(seconds >= min && seconds <= MaxSeconds))
        {
            AppLog.WriteError($"can't set wheel {what} to {seconds}, it's {min} to {MaxSeconds} seconds");
            return false;
        }

        if (seconds != field)
        {
            field = seconds;
            RaiseSettingsChanged();
        }
        return true;
    }



    private bool TrySetVolume(double volume, ref double field, string what)
    {
        if (!(volume is >= 0 and <= 1))
        {
            AppLog.WriteError($"can't set wheel {what} volume to {volume}, it's 0 to 1");
            return false;
        }

        if (volume != field)
        {
            field = volume;
            RaiseSettingsChanged();
        }
        return true;
    }



    private void SetText(ref string field, string value)
    {
        if (value == field) return;
        field = value;
        RaiseSettingsChanged();
    }



    // model callbacks



    private void OnOptionsChanged()
    {
        OptionsChanged?.Invoke();
        RaiseSettingsChanged();
    }



    // disposal



    public override void Dispose()
    {
        base.Dispose();
        _options.Changed -= OnOptionsChanged;
        _options.Dispose();
    }
}
