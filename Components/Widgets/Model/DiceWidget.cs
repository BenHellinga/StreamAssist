using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using StreamAssist.Core.Utilities;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Model;



// one die as it's saved: its sides and its own colours (empty: the widget's)
public sealed class DieData
{
    [JsonPropertyName("sides")] public int Sides { get; set; } = 6;
    [JsonPropertyName("color")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Color { get; set; } = "";
    [JsonPropertyName("numberColor")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string NumberColor { get; set; } = "";
}



// what a roll changes on its widget before it's queued (null: as it is): these become the box's settings
public sealed record DiceChanges(
    IReadOnlyList<DieData>? Dice = null, double? RollSeconds = null, double? ShowSeconds = null, double? DieSize = null,
    string? Color = null, string? NumberColor = null, int? BoardWidth = null, int? BoardHeight = null, bool? ShowTotal = null,
    string? HitSound = null, string? LandSound = null, double? HitVolume = null, double? LandVolume = null, string? OutputDevice = null);



// one die's roll, decided when its roll's turn comes: its number (Result, picked fairly), the number on the face the
// physics landed it on (Shown: those two numbers swap places on it, so it lands on Result), whether that face is
// underneath (ShowBig: a d4's, so its number is drawn big on it once it lands), its colours, and where it is every
// DiceMotion.SampleSeconds: x, y on the board, how high it's bounced (0 to 1) and its turn (a quaternion: w, x, y, z)
public sealed record DieRoll(DieShape Shape, int Result, int Shown, bool ShowBig, string Color, string NumberColor, float[] Path)
{
    public const int Stride = 7;

    // the number a face shows on this die (Shown and Result swapped)
    public int LabelOf(int label) => DiceNumbers.Swapped(label, Shown, Result);
}



// a roll's motion: every die's, over Seconds, and when they hit something (the table, an edge, each other: the hit sounds)
public sealed class DiceMotion
{
    public const double SampleSeconds = 1.0 / 40;

    public IReadOnlyList<DieRoll> Dice { get; }
    public double Seconds { get; }
    public IReadOnlyList<TimeSpan> Hits { get; }
    public int Total => Dice.Sum(d => d.Result);



    public DiceMotion(IReadOnlyList<DieRoll> dice, double seconds, IReadOnlyList<TimeSpan> hits)
    {
        Dice = dice;
        Seconds = seconds;
        Hits = hits;
    }



    // where a die is that far in (between its two samples either side)
    public (double X, double Y, double H) PositionAt(int die, double seconds)
    {
        var (path, i, f) = At(die, seconds);
        double Lerp(int k) => path[i * DieRoll.Stride + k] + (path[(i + 1) * DieRoll.Stride + k] - path[i * DieRoll.Stride + k]) * f;
        return (Lerp(0), Lerp(1), Lerp(2));
    }



    // how a die is turned that far in
    public Mat3 OrientationAt(int die, double seconds)
    {
        var (path, i, f) = At(die, seconds);
        Quat Turn(int s) => new(path[s * DieRoll.Stride + 3], path[s * DieRoll.Stride + 4], path[s * DieRoll.Stride + 5], path[s * DieRoll.Stride + 6]);
        return Quat.Lerp(Turn(i), Turn(i + 1), f).ToMat3();
    }



    // the dice thrown onto a width x height board (pixels), each size wide, as real dice (DicePhysics), that roll sped
    // up or slowed down to last seconds; then each one's number picked fairly (every face as likely) and swapped with
    // the one it physically landed on
    public static DiceMotion Simulate(IReadOnlyList<(int Sides, string Color, string NumberColor)> dice, double seconds, double width, double height, double size, Random random)
    {
        var unit = size / 2; // pixels in a die radius
        var (simulated, simSeconds, simHits) = DicePhysics.Simulate([.. dice.Select(d => d.Sides)], width / unit, height / unit, random);
        var speed = simSeconds / seconds; // physics seconds a second

        var samples = (int)Math.Ceiling(seconds / SampleSeconds) + 1;
        var rolls = new List<DieRoll>();
        for (var d = 0; d < simulated.Length; d++)
        {
            var die = simulated[d];
            var path = new float[samples * DieRoll.Stride];
            var previous = new Quat(1, 0, 0, 0);
            for (var s = 0; s < samples; s++)
            {
                var at = Math.Min(s * SampleSeconds, seconds) * speed / DicePhysics.SampleSeconds;
                var i = Math.Min((int)at, die.Positions.Length - 2);
                var f = Math.Clamp(at - i, 0, 1);
                if (i < 0) (i, f) = (0, 0); // a single physics sample
                var j = Math.Min(i + 1, die.Positions.Length - 1);
                var p = die.Positions[i] + (die.Positions[j] - die.Positions[i]) * f;
                var q = Quat.Lerp(die.Turns[i], die.Turns[j], f);
                if (q.Dot(previous) < 0) q = q.Negated; // the same turn either way: kept on the near side, so drawing between samples is smooth
                previous = q;

                // how high it's bounced: its lowest corner above the table, 4 radii up being as high as it's drawn
                var turn = q.ToMat3();
                var lowest = die.Shape.Vertices.Min(v => turn.Apply(v).Z) + p.Z;
                float[] values = [(float)(p.X * unit), (float)(p.Y * unit), (float)Math.Clamp(lowest / 4, 0, 1), (float)q.W, (float)q.X, (float)q.Y, (float)q.Z];
                values.CopyTo(path, s * DieRoll.Stride);
            }

            var result = dice[d].Sides == 0 ? 0 : random.Next(1, dice[d].Sides + 1); // a d0 is always 0
            rolls.Add(new DieRoll(die.Shape, result, die.Face.Label, !die.Top, dice[d].Color, dice[d].NumberColor, path));
        }

        var hits = simHits.Select(t => TimeSpan.FromSeconds(Math.Min(t / speed, seconds))).Order().ToList();
        return new DiceMotion(rolls, seconds, hits);
    }



    // a die's path and the two samples either side of that far in (i, i + 1) and how far between them (f)
    private (float[] Path, int I, double F) At(int die, double seconds)
    {
        var path = Dice[die].Path;
        var count = path.Length / DieRoll.Stride;
        if (count < 2) return (path, 0, 0); // never: a roll is at least 0.5 s, so 21 samples
        var at = Math.Clamp(seconds / SampleSeconds, 0, count - 1);
        var i = Math.Min((int)at, count - 2);
        return (path, i, at - i);
    }
}



// one queued roll: the widget's settings as they were when it was queued. Its Motion (the numbers, every die's path) is
// made when its turn comes; it rolls for RollSeconds, lands (Landed: the numbers and total show for ShowSeconds), then
// it's done
public sealed class DiceRun(string label, DiceChanges settings) : WidgetRun(label)
{
    public IReadOnlyList<DieData> Dice { get; } = settings.Dice ?? [];
    public double RollSeconds { get; } = settings.RollSeconds ?? 3;
    public double ShowSeconds { get; } = settings.ShowSeconds ?? 4;
    public double DieSize { get; } = settings.DieSize ?? 120;
    public string Color { get; } = settings.Color ?? DiceWidget.DefaultColor;
    public string NumberColor { get; } = settings.NumberColor ?? "#FFFFFF";
    public int BoardWidth { get; } = settings.BoardWidth ?? 1280;
    public int BoardHeight { get; } = settings.BoardHeight ?? 720;
    public bool ShowTotal { get; } = settings.ShowTotal ?? true;
    public (string Path, double Volume) Hit { get; } = (settings.HitSound ?? "", settings.HitVolume ?? 0.4);
    public (string Path, double Volume) Land { get; } = (settings.LandSound ?? "", settings.LandVolume ?? 0.5);
    public string OutputDevice { get; } = settings.OutputDevice ?? "Default";
    public DiceMotion? Motion { get; private set; } // null until it's worked out (or if that failed: then it's skipped)
    public bool Landed { get; internal set; }
    public IReadOnlyList<int> Rolls => Landed && Motion != null ? Motion.Dice.Select(d => d.Result).ToList() : [];
    public int Total => Landed && Motion != null ? Motion.Total : 0;



    // works out its motion (the physics: up to a couple of seconds for a hundred many-sided dice) in the background, so
    // the app never waits for it; its turn waits for it instead (Ready). In place while runs don't go in the background
    // (the tests)
    internal void PrepareMotion(string widget)
    {
        var dice = Dice.Select(d => (d.Sides, d.Color, d.NumberColor)).ToList();
        void Work()
        {
            try
            {
                Motion = DiceMotion.Simulate(dice, RollSeconds, BoardWidth, BoardHeight, DieSize, Random.Shared);
            }
            catch (Exception ex)
            {
                UiThread.Post(() => AppLog.WriteError($"can't roll dice '{widget}', physics failed ({ex.Message})"));
            }
        }

        if (UiThread.RunsInBackground) Ready = Task.Run(Work);
        else Work();
    }
}



// a die as it's drawn right now (the preview; the page works out the same from the run it's sent): Result is the number
// it lands on (the preview's resting dice show their highest), swapped on it with Shown (see DieRoll); ShowBig: its
// number is drawn big on it once it's landed (it landed on a face underneath, or its faces are small)
public sealed record DiePose(DieShape Shape, int Result, int Shown, bool ShowBig, string Color, string NumberColor, double X, double Y, double H, Mat3 Turn)
{
    public int LabelOf(int label) => DiceNumbers.Swapped(label, Shown, Result);
}



// the dice as they're drawn right now: the board, each die's size, the dice (lowest first, so higher ones are drawn
// over them), whether they've landed, the total to show (null for none) and how faded in they are
public sealed record DiceFrame(int BoardWidth, int BoardHeight, double DieSize, IReadOnlyList<DiePose> Dice, bool Landed, int? Total, double Alpha);



// dice thrown onto the board (a rectangle: the OBS source) from one of its edges, tumbling and bouncing off its edges
// and each other like real dice (DicePhysics), coming to a stop showing their numbers (and their total, with more than
// one), for its Show Time, then gone. Rolls are queued (its box's Add to Queue, a script), each with the dice and
// settings it was queued with (a script's changes become the widget's own). Each die's number is picked fairly when its
// roll's turn comes; its path is worked out then too, so the page and preview only draw it. Its settings are saved; its
// queue only while the app runs. The WidgetManager times the running roll (hit sounds, Land and the land sound, then
// Finish)
public sealed class DiceWidget : QueueWidget
{
    // constants



    public const string DefaultColor = "#C62828";
    public const double MaxSeconds = 60;



    // private



    private List<DieData> _dice;
    private double _rollSeconds;
    private double _showSeconds;
    private double _dieSize;
    private string _color;
    private string _numberColor;
    private int _boardWidth;
    private int _boardHeight;
    private bool _showTotal;
    private string _hitSound;
    private string _landSound;
    private double _hitVolume;
    private double _landVolume;
    private string _outputDevice;
    private IReadOnlyList<int> _lastRolls;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.Dice;
    [JsonIgnore] public IReadOnlyList<DieData> Dice => _dice;
    [JsonIgnore] public string DiceText => Notation(_dice); // e.g. "2d6 1d20"
    [JsonIgnore] public double RollSeconds => _rollSeconds;
    [JsonIgnore] public double ShowSeconds => _showSeconds;
    [JsonIgnore] public double DieSize => _dieSize;
    [JsonIgnore] public string Color => _color;
    [JsonIgnore] public string NumberColor => _numberColor;
    [JsonIgnore] public int BoardWidth => _boardWidth;
    [JsonIgnore] public int BoardHeight => _boardHeight;
    [JsonIgnore] public bool ShowTotal => _showTotal;
    [JsonIgnore] public string HitSound => _hitSound; // inside Assets/, empty: the built-in tick
    [JsonIgnore] public string LandSound => _landSound; // empty: the built-in chime
    [JsonIgnore] public double HitVolume => _hitVolume;
    [JsonIgnore] public double LandVolume => _landVolume;
    [JsonIgnore] public string OutputDevice => _outputDevice;
    [JsonIgnore] public DiceRun? Rolling => Current as DiceRun; // rolling or showing its numbers
    [JsonIgnore] public IReadOnlyList<int> LastRolls => _lastRolls; // the last roll that landed, this session
    [JsonIgnore] public int LastTotal => _lastRolls.Sum();



    // json (values out of range load as the defaults)



    [JsonInclude] [JsonPropertyName("dice")]
    private List<DieData> JsonDice
    {
        get => _dice;
        set => _dice = value is { Count: > 0 and <= Die.MaxDice } && value.All(d => d.Sides is >= 0 and <= Die.MaxSides) ? value : DefaultDice();
    }

    [JsonInclude] [JsonPropertyName("rollSeconds")]
    private double JsonRollSeconds { get => _rollSeconds; set => _rollSeconds = value is >= 0.5 and <= 30 ? value : 3; }

    [JsonInclude] [JsonPropertyName("showSeconds")]
    private double JsonShowSeconds { get => _showSeconds; set => _showSeconds = value is >= 0 and <= MaxSeconds ? value : 4; }

    [JsonInclude] [JsonPropertyName("dieSize")]
    private double JsonDieSize { get => _dieSize; set => _dieSize = value is >= 10 and <= 1000 ? value : 120; }

    [JsonInclude] [JsonPropertyName("color")]
    private string JsonColor { get => _color; set => _color = WidgetOptionList.ParseColor(value ?? "") ?? DefaultColor; }

    [JsonInclude] [JsonPropertyName("numberColor")]
    private string JsonNumberColor { get => _numberColor; set => _numberColor = WidgetOptionList.ParseColor(value ?? "") ?? "#FFFFFF"; }

    [JsonInclude] [JsonPropertyName("boardWidth")]
    private int JsonBoardWidth { get => _boardWidth; set => _boardWidth = value is >= 100 and <= 4000 ? value : 1280; }

    [JsonInclude] [JsonPropertyName("boardHeight")]
    private int JsonBoardHeight { get => _boardHeight; set => _boardHeight = value is >= 100 and <= 4000 ? value : 720; }

    [JsonInclude] [JsonPropertyName("showTotal")]
    private bool JsonShowTotal { get => _showTotal; set => _showTotal = value; }

    [JsonInclude] [JsonPropertyName("hitSound")]
    private string JsonHitSound { get => _hitSound; set => _hitSound = value ?? ""; }

    [JsonInclude] [JsonPropertyName("landSound")]
    private string JsonLandSound { get => _landSound; set => _landSound = value ?? ""; }

    [JsonInclude] [JsonPropertyName("hitVolume")]
    private double JsonHitVolume { get => _hitVolume; set => _hitVolume = Math.Clamp(value, 0, 1); }

    [JsonInclude] [JsonPropertyName("landVolume")]
    private double JsonLandVolume { get => _landVolume; set => _landVolume = Math.Clamp(value, 0, 1); }

    [JsonInclude] [JsonPropertyName("outputDevice")]
    private string JsonOutputDevice { get => _outputDevice; set => _outputDevice = value ?? "Default"; }



    // events



    public event Action? RollLanded; // a roll stopped, its numbers show



    // constructor



    public DiceWidget()
    {
        _dice = DefaultDice();
        _rollSeconds = 3;
        _showSeconds = 4;
        _dieSize = 120;
        _color = DefaultColor;
        _numberColor = "#FFFFFF";
        _boardWidth = 1280;
        _boardHeight = 720;
        _showTotal = true;
        _hitSound = "";
        _landSound = "";
        _hitVolume = 0.4;
        _landVolume = 0.5;
        _outputDevice = "Default";
        _lastRolls = [];
    }



    // public api: settings (each logs why it's refused; a script's roll checks them all first with Check)



    public bool TryApply(DiceChanges changes)
    {
        if (Check(changes) is { Length: > 0 } error)
        {
            AppLog.WriteError($"can't set dice '{Name}', {error}");
            return false;
        }

        Apply(changes);
        return true;
    }



    // the box's Dice box: notation like "2d6 1d20" (the same text again keeps the dice's own colours)
    public bool TrySetDiceText(string text)
    {
        if (text.Trim() == DiceText) return true;

        try
        {
            return TryApply(new DiceChanges(Dice: Die.Parse(text).Select(d => new DieData { Sides = d.Sides }).ToList()));
        }
        catch (StreamAssistException ex)
        {
            AppLog.WriteError($"can't set dice '{Name}', {ex.Message}");
            return false;
        }
    }



    // what's wrong with a roll's settings ("" if nothing)
    public static string Check(DiceChanges changes)
    {
        if (changes.Dice is { } dice)
        {
            if (dice.Count == 0) return "no dice given";
            if (dice.Count > Die.MaxDice) return $"more than {Die.MaxDice} dice";
            if (dice.FirstOrDefault(d => d.Sides is < 0 or > Die.MaxSides) is { } bad) return $"a die with {bad.Sides} sides (dice have 0 to {Die.MaxSides})";
            if (dice.FirstOrDefault(d => !IsColorOrEmpty(d.Color) || !IsColorOrEmpty(d.NumberColor)) is { } colored)
                return $"'{(IsColorOrEmpty(colored.Color) ? colored.NumberColor : colored.Color)}' isn't a colour like #FFFFFF";
        }
        if (changes.RollSeconds is { } roll && !(roll >= 0.5 && roll <= 30)) return $"roll time {Format(roll)} isn't 0.5 to 30 seconds";
        if (changes.ShowSeconds is { } show && !(show >= 0 && show <= MaxSeconds)) return $"show time {Format(show)} isn't 0 to {MaxSeconds} seconds";
        if (changes.DieSize is { } size && !(size >= 10 && size <= 1000)) return $"die size {Format(size)} isn't 10 to 1000";
        if (changes.Color is { } color && WidgetOptionList.ParseColor(color) == null) return $"'{color}' isn't a colour like #FFFFFF";
        if (changes.NumberColor is { } numberColor && WidgetOptionList.ParseColor(numberColor) == null) return $"'{numberColor}' isn't a colour like #FFFFFF";
        if (changes.BoardWidth is { } width && width is < 100 or > 4000) return $"board width {width} isn't 100 to 4000";
        if (changes.BoardHeight is { } height && height is < 100 or > 4000) return $"board height {height} isn't 100 to 4000";
        if (changes.HitVolume is { } hit && !(hit is >= 0 and <= 1)) return $"hit volume {Format(hit)} isn't 0 to 1";
        if (changes.LandVolume is { } land && !(land is >= 0 and <= 1)) return $"land volume {Format(land)} isn't 0 to 1";
        return "";
    }



    // public api: rolling



    // queues a roll, its changes (checked first, all or nothing) made the widget's own. Null with an error for a bad
    // change; null and no error (quietly nothing) while it's off
    public DiceRun? TryQueueRoll(DiceChanges? changes, string label, out string error, Action? whenStarts = null, Action<RunOutcome>? whenEnds = null)
    {
        error = "";
        if (IsDisabled) return null;

        if (changes != null)
        {
            error = Check(changes);
            if (error != "") return null;
            Apply(changes);
        }

        var run = new DiceRun(label, Settings()) { WhenStarts = whenStarts, WhenEnds = whenEnds };
        run.PrepareMotion(Name);
        return TryQueue(run) ? run : null;
    }



    // the widget's settings as a roll takes them (its own copy of the dice)
    public DiceChanges Settings() => new(_dice.Select(d => new DieData { Sides = d.Sides, Color = d.Color, NumberColor = d.NumberColor }).ToList(),
        _rollSeconds, _showSeconds, _dieSize, _color, _numberColor, _boardWidth, _boardHeight, _showTotal, _hitSound, _landSound, _hitVolume, _landVolume, _outputDevice);



    // the running roll has stopped (the WidgetManager, once its time is up): its numbers show until the WidgetManager
    // finishes it after its Show Time
    public void Land(DiceRun run)
    {
        if (run != Current || run.Landed || run.Motion == null) return;

        run.Landed = true;
        _lastRolls = run.Rolls;
        RollLanded?.Invoke();
        RaiseDrawChanged();
    }



    // the dice as they're drawn now: the running roll where it is (rolling, or landed and fading out at the end of its
    // Show Time), otherwise the box's dice lying in a row showing their highest number (the preview's resting look)
    public DiceFrame Frame()
    {
        if (Rolling is { Motion: { } motion } run)
        {
            var t = run.Elapsed.TotalSeconds;
            var poses = motion.Dice.Select((d, i) =>
            {
                var (x, y, h) = motion.PositionAt(i, t);
                return new DiePose(d.Shape, d.Result, d.Shown, DiceNumbers.IsBig(d.ShowBig, d.Shape.Sides), ColorOf(d.Color, run.Color),
                    ColorOf(d.NumberColor, run.NumberColor), x, y, h, motion.OrientationAt(i, t));
            }).OrderBy(p => p.H).ToList();
            var landed = run.Landed; // the WidgetManager lands it when its time is up
            var end = motion.Seconds + run.ShowSeconds;
            var alpha = landed ? Math.Clamp((end - t) / 0.4, 0, 1) : 1;
            int? total = landed && run.ShowTotal && motion.Dice.Count > 1 ? motion.Total : null;
            return new DiceFrame(run.BoardWidth, run.BoardHeight, run.DieSize, poses, landed, total, alpha);
        }

        // resting: in rows across the middle of the board
        var count = _dice.Count;
        var perRow = Math.Max(1, (int)Math.Floor(_boardWidth / (_dieSize * 1.15)));
        var rows = (count + perRow - 1) / perRow;
        var resting = _dice.Select((d, i) =>
        {
            var shape = DieShape.For(d.Sides);
            var (row, col) = (i / perRow, i % perRow);
            var inRow = Math.Min(perRow, count - row * perRow);
            var x = _boardWidth / 2.0 + (col - (inRow - 1) / 2.0) * _dieSize * 1.15;
            var y = _boardHeight / 2.0 + (row - (rows - 1) / 2.0) * _dieSize * 1.15;
            return new DiePose(shape, d.Sides, d.Sides, false, ColorOf(d.Color, _color), ColorOf(d.NumberColor, _numberColor), x, y, 0, RestingTurn(shape));
        }).ToList();
        return new DiceFrame(_boardWidth, _boardHeight, _dieSize, resting, false, null, 1);
    }



    // a resting die shows its highest face (a d0 its sad one); a d1's strip is tipped back so its twist shows
    private static Mat3 RestingTurn(DieShape shape)
    {
        if (!shape.IsSurface) return DieShape.Resting(shape.FaceOf(Math.Max(1, shape.Sides)), 0);
        var (c, s) = (Math.Cos(0.9), Math.Sin(0.9));
        return new Mat3(1, 0, 0, 0, c, -s, 0, s, c);
    }



    // helpers



    // dice as notation, consecutive ones with the same sides together ("2d6 1d20")
    public static string Notation(IReadOnlyList<DieData> dice)
    {
        var parts = new List<string>();
        for (var i = 0; i < dice.Count;)
        {
            var j = i;
            while (j < dice.Count && dice[j].Sides == dice[i].Sides) j++;
            parts.Add($"{j - i}d{dice[i].Sides}");
            i = j;
        }
        return string.Join(" ", parts);
    }



    public static string ColorOf(string own, string fallback) => own == "" ? fallback : own;



    private static List<DieData> DefaultDice() => [new() { Sides = 6 }, new() { Sides = 6 }];



    private static bool IsColorOrEmpty(string? color) => string.IsNullOrWhiteSpace(color) || WidgetOptionList.ParseColor(color) != null;



    private void Apply(DiceChanges changes)
    {
        var changed = false;
        void Set<T>(ref T field, T? value) where T : notnull
        {
            if (value is null || value.Equals(field)) return;
            field = value;
            changed = true;
        }

        if (changes.Dice is { } dice)
        {
            _dice = dice.Select(d => new DieData
            {
                Sides = d.Sides,
                Color = WidgetOptionList.ParseColor(d.Color ?? "") ?? "",
                NumberColor = WidgetOptionList.ParseColor(d.NumberColor ?? "") ?? "",
            }).ToList();
            changed = true;
        }
        if (changes.RollSeconds is { } roll) Set(ref _rollSeconds, roll);
        if (changes.ShowSeconds is { } show) Set(ref _showSeconds, show);
        if (changes.DieSize is { } size) Set(ref _dieSize, size);
        Set(ref _color, changes.Color is { } color ? WidgetOptionList.ParseColor(color) : null);
        Set(ref _numberColor, changes.NumberColor is { } numberColor ? WidgetOptionList.ParseColor(numberColor) : null);
        if (changes.BoardWidth is { } width) Set(ref _boardWidth, width);
        if (changes.BoardHeight is { } height) Set(ref _boardHeight, height);
        if (changes.ShowTotal is { } total) Set(ref _showTotal, total);
        Set(ref _hitSound, changes.HitSound?.Trim());
        Set(ref _landSound, changes.LandSound?.Trim());
        if (changes.HitVolume is { } hit) Set(ref _hitVolume, hit);
        if (changes.LandVolume is { } land) Set(ref _landVolume, land);
        Set(ref _outputDevice, changes.OutputDevice is { } device ? (device.Trim() == "" ? "Default" : device.Trim()) : null);
        if (changed) RaiseSettingsChanged();
    }



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
