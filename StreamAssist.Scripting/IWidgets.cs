using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// The widgets drawn on stream (the Widgets tab), found by name in the widgets config in use. An unknown widget, or
/// one of another kind, is an error (a <see cref="StreamAssistException"/>). Files are inside Assets (e.g. "Images/hat.png").
/// <para>
/// Wheels, plinko boards, dice, alerts and clips are queues: each spin, drop, roll, alert or clip waits its turn, and its task
/// finishes once it has ended (await it, or don't to carry on straight away). Anything set in the request also becomes
/// the widget's settings in its box (saved); anything left null uses what the box has. A widget that's off ignores
/// new ones (<see cref="RunOutcome.Ignored"/>); hidden, it still runs, just not on stream.
/// </para>
/// </summary>
public interface IWidgets
{
    /// <summary>Shows (On), hides (Off) or toggles a widget on stream (hidden, it still runs).</summary>
    void SetVisible(string widget, Switch change);

    /// <summary>
    /// Reloads every OBS browser source showing a widget canvas (OBS's "Refresh cache of current page" button), e.g. after
    /// OBS was opened before the app: OBS never retries a page that failed to load. Gives how many were reloaded.
    /// </summary>
    Task<int> RefreshInObsAsync();



    // where widgets are: each is in a box on a canvas (a browser source in OBS)



    /// <summary>Where a widget's box is on its canvas, in the canvas's pixels. A widget drawn in more than one place (a
    /// meter: "Meter" and "Alarm") has a box for each region, picked by name (case ignored); empty: its first.</summary>
    WidgetPlacement GetPlacement(string widget, string region = "");

    /// <summary>Moves, resizes or turns a widget's box, or one region's (only what isn't null changes; saved, like dragging
    /// it on its canvas). Width and height are 8 to 16384.</summary>
    void SetPlacement(string widget, PlacementChanges changes, string region = "");

    /// <summary>Moves a widget to another canvas of the config in use, in front of its widgets, keeping its box.</summary>
    void MoveToCanvas(string widget, string canvas);

    /// <summary>Turns a canvas of the config in use on (On), off (Off) or the other way (Toggle), saved. Off, its OBS page
    /// draws nothing and every widget on it counts as off (new runs are ignored, queues end); on, each is as it was.</summary>
    void SetCanvasOn(string canvas, Switch change);



    // queues: wheels, plinko boards, alerts, clips



    /// <summary>Whether a wheel, plinko board, dice, alert or clip widget has one running now (spinning, dropping, rolling, showing, playing).</summary>
    bool IsRunning(string widget);

    /// <summary>How many are waiting behind the one running.</summary>
    int CountQueued(string widget);

    /// <summary>Ends the one running now (<see cref="RunOutcome.Skipped"/>); the next one starts (once resumed, if it's paused).</summary>
    void Skip(string widget);

    /// <summary>Ends the one running and drops every waiting one (<see cref="RunOutcome.Removed"/>).</summary>
    void ClearQueue(string widget);

    /// <summary>Pauses or resumes a queue widget (its box's pause button). Paused, the one running stops where it is
    /// (a spin, the balls, an alert's picture and sound; a clip can't be paused, so it plays on) and nothing new starts;
    /// new ones still queue. Its task waits with it. Only while the app runs.</summary>
    void SetPaused(string widget, bool paused);

    /// <summary>Whether a queue widget is paused.</summary>
    bool IsPaused(string widget);



    // wheels



    /// <summary>
    /// Queues a spin and finishes once it has stopped and shown its winner. Its options, times and sounds become the
    /// wheel's (null: the wheel's own). The winner is picked by weight when the spin starts.
    /// </summary>
    Task<WheelResult> SpinWheelAsync(string wheel, WheelSpin? spin = null);

    /// <summary>Adds an option (saved with the wheel). Weight is how likely it is and how wide its slice; color like #FF8800, empty takes the next one.</summary>
    void AddWheelOption(string wheel, string option, double weight = 1, string color = "");

    /// <summary>Takes an option off (by its text, case ignored).</summary>
    void RemoveWheelOption(string wheel, string option);

    /// <summary>Takes every option off.</summary>
    void ClearWheel(string wheel);

    /// <summary>The wheel's options, top to bottom.</summary>
    IReadOnlyList<string> GetWheelOptions(string wheel);

    /// <summary>The option it last landed on (empty until it has spun since the app started).</summary>
    string GetWheelWinner(string wheel);



    // plinko



    /// <summary>
    /// Queues a drop and finishes once its balls have landed and its result has shown. Its buckets, board and sounds
    /// become the board's (null: the board's own).
    /// </summary>
    Task<PlinkoResult> DropPlinkoAsync(string plinko, PlinkoDrop? drop = null);

    /// <summary>The last finished drop: every bucket in landing order, and its result (most landed in, or the sum, as the widget is set).</summary>
    PlinkoResult GetPlinkoResult(string plinko);



    // dice



    /// <summary>
    /// Queues a roll and finishes once the dice have landed and shown for their Show Time. Its dice and settings become
    /// the widget's (null: its own). Each die's number is picked when the roll starts, every face as likely, e.g.
    /// <c>var roll = await Widgets.RollDiceAsync("Dice", new DiceRoll { Dice = Die.Parse("2d6") });</c> then
    /// <c>roll.Total</c> or <c>roll.Rolls</c>.
    /// </summary>
    Task<DiceResult> RollDiceAsync(string dice, DiceRoll? roll = null);

    /// <summary>The last finished roll: each die's number (in the order the dice were given) and their total.</summary>
    DiceResult GetDiceResult(string dice);



    // alerts



    /// <summary>
    /// Queues an alert: an image, gif or video with text under it, faded in and out, for its time (or as long as its
    /// video with <see cref="Alert.StretchToVideo"/>). Its sound (the video's own, or <see cref="Alert.Sound"/>) is played
    /// by the app, fading with it. Finishes once it has gone.
    /// </summary>
    Task<RunOutcome> ShowAlertAsync(string alert, Alert? show = null);



    // clips



    /// <summary>
    /// Queues a random clip of a channel (one of its most viewed that fits the widget's settings), or the clip a link is
    /// to (whatever its length), and finishes once it has played. <see cref="ClipResult.Clip"/> is null when the channel
    /// has none that fit.
    /// </summary>
    Task<ClipResult> PlayClipAsync(string clipWidget, ClipPlay play);



    // image party



    /// <summary>
    /// Adds an image or gif bouncing around, for that many seconds (null: until it's removed). Size is how wide and
    /// speed pixels a second (null: 200, before the party's multipliers).
    /// </summary>
    void AddImage(string party, string file, double? seconds = null, double? size = null, double? speed = null);

    /// <summary>
    /// Adds count copies, all the same: for that many seconds (null: until removed), that size and speed (null: 200).
    /// </summary>
    void AddImages(string party, string file, int count, double? seconds = null, double? size = null, double? speed = null);

    /// <summary>
    /// Adds count copies, each with its own time, size and speed from <paramref name="look"/>, called once a copy so
    /// any of them can be random, e.g. so they leave at different times:
    /// <c>() => new(Size: Between(20, 40), Seconds: Between(240, 360))</c>. Anything left null: until removed / 200.
    /// </summary>
    void AddImages(string party, string file, int count, Func<PartyLook> look);

    /// <summary>Takes every copy of a file off (case ignored).</summary>
    void RemoveImages(string party, string file);

    /// <summary>Takes every item off.</summary>
    void ClearParty(string party);

    /// <summary>Changes the party's own settings (only the ones that aren't null).</summary>
    void SetParty(string party, PartyChanges changes);



    // mic bounce



    /// <summary>How high it rises at full loudness, in pixels (0 to 2000).</summary>
    void SetBounceHeight(string bounce, double pixels);

    /// <summary>Swaps its idle or talking image (an empty talking image uses the idle one).</summary>
    void SetBounceImage(string bounce, string file, bool talking = false);



    // meter



    /// <summary>
    /// Raises the meter that many steps (negative lowers it), stopping at empty and full; gives the level it's at
    /// now. While it's full its alarm goes. Its level is this session's (empty at startup).
    /// </summary>
    int ChangeMeter(string meter, int by);

    /// <summary>Sets the meter's level, 0 (empty) to its steps (full).</summary>
    void SetMeter(string meter, int level);

    /// <summary>The meter's level, 0 (empty) to its steps (full).</summary>
    int GetMeter(string meter);
}



/// <summary>How a queued spin, drop, alert or clip ended.</summary>
public enum RunOutcome
{
    /// <summary>It ran to its end.</summary>
    Finished,

    /// <summary>It was running and was ended early (Skip, or the widget was turned off).</summary>
    Skipped,

    /// <summary>It was taken out of the queue before it started.</summary>
    Removed,

    /// <summary>It never queued: the widget is off (or a clip's channel had none that fit).</summary>
    Ignored,
}



/// <summary>A wheel option or plinko bucket: its text (what it wins), weight (how likely, how wide), colour (#FF8800, empty: the next one) and label (what's written on it instead of its text, e.g. <c>"?"</c>; empty: its text). A plain string works too.</summary>
public sealed record Choice(string Text, double Weight = 1, string Color = "", string Label = "")
{
    public static implicit operator Choice(string text) => new(text);
}



/// <summary>One spin. Everything is optional: null keeps the wheel's own (set ones become the wheel's).</summary>
public sealed class WheelSpin
{
    /// <summary>What its queue row says (null: the binding's name).</summary>
    public string? Label { get; init; }

    /// <summary>Seconds the widget shows this spin (its new options) before it spins (0 to 60; null: the widget's Start Delay, which this becomes).</summary>
    public double? StartDelay { get; init; }

    /// <summary>The wheel's options from now on, e.g. <c>["Pushups", new Choice("Squats", 3)]</c>.</summary>
    public IReadOnlyList<Choice>? Options { get; init; }

    public double? SpinSeconds { get; init; }
    /// <summary>How long the winner shows once it stops.</summary>
    public double? WinnerSeconds { get; init; }
    /// <summary>Inside Assets; "" for the built-in one.</summary>
    public string? TickSound { get; init; }
    public string? WinSound { get; init; }
    /// <summary>0 to 1 (0: silent).</summary>
    public double? TickVolume { get; init; }
    public double? WinVolume { get; init; }
    public string? OutputDevice { get; init; }

    /// <summary>Runs when its turn comes and it starts spinning.</summary>
    public Func<Task>? WhenStarts { get; init; }
}



/// <summary>How a spin ended, and its winner (empty unless it finished).</summary>
public sealed record WheelResult(RunOutcome Outcome, string Winner);



/// <summary>How a plinko board adds up a drop: the bucket most balls landed in, or the buckets' numbers added up.</summary>
public enum PlinkoMode { Most, Sum }



/// <summary>One drop. Everything else is optional: null keeps the board's own (set ones become the board's).</summary>
public sealed class PlinkoDrop
{
    public string? Label { get; init; }

    /// <summary>How many balls (1 or more, up to the board's Max Balls).</summary>
    public int Balls { get; init; } = 1;

    /// <summary>The board's buckets from now on, left to right.</summary>
    public IReadOnlyList<Choice>? Buckets { get; init; }

    public int? Rows { get; init; }
    /// <summary>1 is normal.</summary>
    public double? Gravity { get; init; }
    /// <summary>0 to 1.</summary>
    public double? Bounciness { get; init; }
    public bool? BallsCollide { get; init; }
    /// <summary>Seconds between balls at least.</summary>
    public double? DropTempo { get; init; }
    /// <summary>Seconds the board shows this drop's buckets before its first ball drops (0 to 60; null: the board's Start Delay, which this becomes).</summary>
    public double? StartDelay { get; init; }
    /// <summary>How long the result shows.</summary>
    public double? ResultSeconds { get; init; }
    public PlinkoMode? Mode { get; init; }
    public string? PinSound { get; init; }
    public string? WinSound { get; init; }
    public double? PinVolume { get; init; }
    public double? WinVolume { get; init; }
    public string? OutputDevice { get; init; }

    /// <summary>Runs when its turn comes: the board shows its buckets (its first ball drops after <see cref="StartDelay"/>).</summary>
    public Func<Task>? WhenStarts { get; init; }

    /// <summary>Gets each ball's bucket and its number (from 1) as it lands.</summary>
    public Func<string, int, Task>? WhenEachLands { get; init; }
}



/// <summary>A drop's buckets in the order they landed, and its result (both empty unless it finished).</summary>
public sealed record PlinkoResult(RunOutcome Outcome, IReadOnlyList<string> Buckets, string Result);



/// <summary>Whether a die always counts, or its set is rolled twice and only the highest or lowest total does (advantage, disadvantage).</summary>
public enum DiceKeep { All, Highest, Lowest }



/// <summary>
/// One die: how many sides (up to <see cref="MaxSides"/> either way, each a real face of its shape: a d0 is a 0 that slides
/// about and always rolls 0, a d1 a Möbius strip that always rolls 1, a coin, a prism, the usual d4-d20, d10-style dice up
/// to d24, then rounder and rounder ones) and its colours (like #FF8800; empty: the widget's). A die with decimal places
/// (Places: 1 for 5.5 or 20.0, 2 for 20.05) rolls anywhere from 1 to its sides in steps of those places, on the next die up
/// (a d5.5 is a d6), balancing on the edge between two numbers (3.2: mostly on the 3, a fifth of the way to the 4). One
/// between d0 and d1 (a d0.75) rolls from 0 to its sides instead, and is that much of the d1's strip (0.3: 30% of the way
/// round; 0: a sliver), its number shown once it lands.
/// Negative sides (-6) roll a negative number and are drawn inverted. A plain number works too, e.g. <c>[6, 6, 20]</c>.
/// <para>
/// A complex die (Imaginary not 0, e.g. <c>new Die(6, Imaginary: 4)</c>, notation "d(6+4i)") rolls a real number and an
/// imaginary one at once: a 4D shape, the real part's flat die times the imaginary one's, each rolling under its own
/// gravity (a polygon; 2 sides: a coin; 1: a circle that always rolls 1). Each part has 1 to <see cref="MaxComplexSides"/>
/// sides either way (negative: that part rolls negative) and its own decimal places (ImaginaryPlaces for the imaginary
/// one); complex dice only bump into each other.
/// </para>
/// <para>
/// Portion is how much of a die it is (-1 to 1): 1 a whole one; a part (0.5) is a die cut at random, thrown as
/// what's left of it, and counts that share of the numbers showing from above, each as much as it shows (half a d6 showing
/// as much of a 2 as of a 5 counts 1.75; with only its cut showing, the number it's lying on); negative, it's taken away: it
/// fades in where it lands and is thrown backward off the board, counting minus its number (taken-away dice roll on
/// their own, passing through the others; a negative-sided one still cancels out where it covers a normal one); 0 rolls
/// nothing and counts 0 (it keeps "0d6" in the widget's dice). A part complex die is cut on screen instead: it keeps
/// that share of its drawn width.
/// </para>
/// <para>
/// Keep and Set are advantage and disadvantage, easiest made with <see cref="Parse"/>("adv(d20)"): the same dice twice in
/// a row, first with Set 0 then with Set 1, all with the same Keep. Both are thrown; only the set with the highest (or
/// lowest) total counts, the other fades. Not for complex dice (they have no highest).
/// </para>
/// <para>
/// Rule is what happens once they've landed (<see cref="DieRule"/>: "kh3", "!", "r1"...); rerolls and extra dice are thrown
/// in after the rest have landed, up to <see cref="MaxExtraThrows"/> times. Dice in a row with the same Rule are kept or
/// dropped together; IsFirst starts another such set. IsNumber isn't a die at all: its Sides is added to the total
/// (<see cref="Number"/>(5)).
/// </para>
/// </summary>
public sealed record Die(double Sides, string Color = "", string NumberColor = "", int Places = 0, double Imaginary = 0, int ImaginaryPlaces = 0, double Portion = 1,
    DiceKeep Keep = DiceKeep.All, int Set = 0, string Rule = "", bool IsFirst = false, bool IsNumber = false)
{
    /// <summary>The most sides a die can have (either way).</summary>
    public const int MaxSides = 1000;

    /// <summary>The most decimal places a die can have.</summary>
    public const int MaxPlaces = 6;

    /// <summary>The most dice in one roll (a part die counts as one, a 0d one as none).</summary>
    public const int MaxDice = 100;

    /// <summary>The most sides each part of a complex die can have (either way).</summary>
    public const int MaxComplexSides = 10;

    /// <summary>The most complex dice in one roll.</summary>
    public const int MaxComplexDice = 10;

    /// <summary>How many times more dice are thrown in for rerolls and exploding ones, after which they're left as they are.</summary>
    public const int MaxExtraThrows = 5;

    /// <summary>The most a plain number in a roll can be (either way).</summary>
    public const double MaxNumber = 1_000_000;

    /// <summary>Whether there's a die to throw (not a 0d one or a plain number).</summary>
    public bool IsThrown => Portion != 0 && !IsNumber;

    /// <summary>A plain number added to the total, e.g. <c>[20, Die.Number(5)]</c> for "d20+5".</summary>
    public static Die Number(double value) => new(value, IsNumber: true);

    /// <summary>Whether it's a complex die (it has an imaginary part).</summary>
    public bool IsComplex => Imaginary != 0;

    public static implicit operator Die(int sides) => new(sides);
    public static implicit operator Die(double sides) => new(sides);

    /// <summary>
    /// Dice from notation like "4d6 2d20", "d8, 3d10", "1d-6" (negative), "2d5.5" (decimal; the count is 1 when left
    /// out), "2d(6+4i)" (complex: "d(5.5-4i)", "d(-6+4.5i)", "d(-10-10i)"), "1.5d6" (a whole d6 and half of one), "-2d6"
    /// (two taken away) or "0d6" (none), with the widget's colours. "5(0.5d6 0.5d10)" is those dice five times over
    /// ("-(2d6)": taken away), "adv(d20)" and "dis(d20)" (or "adv d20") roll what's inside twice and count the higher or
    /// lower total; they go inside each other, except adv and dis. "d20+5" and
    /// "2d6-1" add a plain number, "d%" is a d100. After dice, or a group of plain ones, what they do once they've landed
    /// (<see cref="DieRule"/>): "4d6kh3", "(d8 d10)kh1", "3d6!", "2d6r1", "5d10>=8". Anything else, or too many dice or sides, throws a
    /// <see cref="StreamAssistException"/> saying what's wrong.
    /// </summary>
    public static IReadOnlyList<Die> Parse(string notation)
    {
        var dice = Read(notation, 0);
        return dice.Count > 0 ? dice : throw new StreamAssistException("no dice given");
    }

    private const int MaxDepth = 10; // brackets inside brackets

    // a group: how many times, adv or dis, what's in its brackets and what its dice do
    private static readonly System.Text.RegularExpressions.Regex Group = new(@"^(-?[\d.]*)(advantage|adv|disadvantage|dis)?\((.*)\)([^()]*)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // one kind of die: how many, its sides (%: 100) or a complex die's, and what it does
    private static readonly System.Text.RegularExpressions.Regex Kind = new(@"^(-?[\d.]*)d(%|-?[\d.]+|\([^()]*\))(.*)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // the dice in notation, or in a group's brackets
    private static List<Die> Read(string notation, int depth)
    {
        if (depth > MaxDepth) throw new StreamAssistException($"brackets go up to {MaxDepth} deep");
        var dice = new List<Die>();
        var parts = Parts(notation);
        for (var p = 0; p < parts.Count; p++)
        {
            var (part, signed) = parts[p];
            if ((signed || (p + 1 < parts.Count && parts[p + 1].Signed)) && TryNumber(part, out var number, out var numberPlaces)) // "d20+5"; not "4 d6"
            {
                if (!(Math.Abs(number) <= MaxNumber) || numberPlaces > MaxPlaces) throw new StreamAssistException($"'{part}': a number is up to {MaxNumber:0} with {MaxPlaces} decimal places");
                dice.Add(Number(number));
                if (dice.Count > MaxDice * 2) throw new StreamAssistException($"more than {MaxDice} dice");
                continue;
            }
            if (part.TrimStart('-').ToLowerInvariant() is "adv" or "advantage" or "dis" or "disadvantage") // "adv d20"
            {
                if (++p == parts.Count) throw new StreamAssistException($"'{part}' needs dice after it");
                part = $"{part}({parts[p].Text})";
            }
            dice.AddRange(Group.Match(part) is { Success: true } group ? Repeated(part, group.Groups[1].Value, group.Groups[2].Value.ToLowerInvariant(), group.Groups[3].Value, group.Groups[4].Value, depth) : Term(part));
            if (dice.Count(d => d.IsThrown) > MaxDice || dice.Count > MaxDice * 2) throw new StreamAssistException($"more than {MaxDice} dice");
            if (dice.Count(d => d.IsComplex && d.IsThrown) > MaxComplexDice) throw new StreamAssistException($"more than {MaxComplexDice} complex dice");
        }
        return dice;
    }

    // a group's dice, as many times as it says (negative: taken away); adv and dis: twice each time, the better or worse set kept
    private static IEnumerable<Die> Repeated(string part, string times, string keep, string inside, string rule, int depth)
    {
        double count = times switch { "" => 1, "-" => -1, _ => TryNumber(times, out var read, out _) ? read : 0 };
        if (count == 0 || count != Math.Floor(count)) throw new StreamAssistException($"'{part}': a group is rolled a whole number of times");
        if (Math.Abs(count) > MaxDice) throw new StreamAssistException($"more than {MaxDice} dice");
        var dice = Read(inside, depth + 1);
        if (dice.Count == 0) throw new StreamAssistException($"'{part}' has no dice in it");
        if (rule != "")
        {
            if (keep != "" || dice.Any(d => d.IsNumber || d.Rule != "" || d.Keep != DiceKeep.All)) throw new StreamAssistException($"'{part}': only plain dice in brackets can have something after them");
            foreach (var die in dice)
                if (DieRule.Problem(rule, die.Sides, die.IsComplex) is { Length: > 0 } bad) throw new StreamAssistException($"'{part}': {bad}");
            dice = With(dice, DieRule.Parse(rule)!);
        }
        if (keep != "")
        {
            if (dice.Any(d => d.Keep != DiceKeep.All)) throw new StreamAssistException($"'{part}': adv and dis can't go inside each other");
            if (dice.Any(d => d.IsComplex)) throw new StreamAssistException($"'{part}': complex dice have no highest or lowest");
            var which = keep.StartsWith('a') ? DiceKeep.Highest : DiceKeep.Lowest;
            dice = [.. dice.Select(d => d with { Keep = which, Set = 0 }), .. dice.Select(d => d with { Keep = which, Set = 1 })];
        }
        if (count < 0) // taking away the highest is the lowest of what's taken away
            dice = [.. dice.Select(d => d with { Sides = d.IsNumber ? -d.Sides : d.Sides, Portion = d.IsNumber ? 1 : -d.Portion, Keep = d.Keep switch { DiceKeep.Highest => DiceKeep.Lowest, DiceKeep.Lowest => DiceKeep.Highest, _ => DiceKeep.All } })];
        if (Math.Abs(count) * dice.Count > MaxDice * 2) throw new StreamAssistException($"more than {MaxDice} dice");
        return Enumerable.Repeat(dice, (int)Math.Abs(count)).SelectMany(d => d);
    }

    // dice doing that once they've landed, kept or dropped as one set
    private static List<Die> With(List<Die> dice, DieRule rule) =>
        [.. dice.Select((d, i) => d with { Rule = rule.ToString(), IsFirst = i == 0 && rule.Pick != DicePick.All })];

    // one kind of die, e.g. "2d6"
    private static List<Die> Term(string part)
    {
        var dice = new List<Die>();
        var match = Kind.Match(part);
        var (times, text, rule) = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
        var count = 1.0;
        var countPlaces = 0;
        if (times == "-") count = -1;
        else if (!match.Success || (times != "" && !TryNumber(times, out count, out countPlaces)) || double.IsInfinity(count))
            throw new StreamAssistException($"'{part}' isn't dice like 2d6");
        if (countPlaces > MaxPlaces) throw new StreamAssistException($"'{part}': a count has up to {MaxPlaces} decimal places");
        if (text == "%") text = "100";
        double sides, imaginary = 0;
        int places, imaginaryPlaces = 0;
        if (text.StartsWith('('))
        {
            // complex: (real ± imaginary i)
            var sign = text.Length > 2 ? text.IndexOfAny(['+', '-'], 2) : -1;
            if (!text.EndsWith("i)", StringComparison.OrdinalIgnoreCase) || sign < 0
                || !TryNumber(text[1..sign], out sides, out places) || !TryNumber(text[sign..^2], out imaginary, out imaginaryPlaces))
                throw new StreamAssistException($"'{part}' isn't a complex die like d(6+4i)");
            if (imaginary == 0) throw new StreamAssistException($"'{part}': each part of a complex die has at least 1 side");
        }
        else if (!TryNumber(text, out sides, out places))
            throw new StreamAssistException($"'{part}' isn't dice like 2d6");
        var whole = Math.Floor(Math.Abs(count));
        var share = Math.Round(Math.Abs(count) - whole, MaxPlaces);
        var direction = Math.Sign(count);
        if (whole + (share > 0 ? 1 : 0) > MaxDice) throw new StreamAssistException($"more than {MaxDice} dice");
        if (Problem(sides, places, imaginary, imaginaryPlaces) is { Length: > 0 } problem) throw new StreamAssistException($"'{part}': {problem}");
        if (DieRule.Problem(rule, sides, imaginary != 0) is { Length: > 0 } wrong) throw new StreamAssistException($"'{part}': {wrong}");
        Die Made(double portion) => new(sides, Places: places, Imaginary: imaginary, ImaginaryPlaces: imaginaryPlaces, Portion: portion);
        for (var i = 0; i < whole; i++) dice.Add(Made(direction));
        if (share > 0) dice.Add(Made(direction * share));
        if (count == 0) dice.Add(Made(0));
        return rule == "" ? dice : With(dice, DieRule.Parse(rule)!);
    }

    /// <summary>
    /// What's wrong with a die with that many sides and decimal places ("" if nothing); with an imaginary part, what's
    /// wrong with it as a complex die.
    /// </summary>
    public static string Problem(double sides, int places = 0, double imaginary = 0, int imaginaryPlaces = 0)
    {
        if (imaginary == 0) return PartProblem(sides, places, MaxSides);
        if (PartProblem(sides, places, MaxComplexSides) is { Length: > 0 } real) return real;
        if (PartProblem(imaginary, imaginaryPlaces, MaxComplexSides) is { Length: > 0 } other) return other;
        return Math.Abs(sides) < 1 || Math.Abs(imaginary) < 1 ? "each part of a complex die has at least 1 side" : "";
    }

    private static string PartProblem(double sides, int places, int most) =>
        double.IsNaN(sides) || Math.Abs(sides) > most ? (most == MaxSides ? $"dice have up to {MaxSides} sides either way" : $"each part of a complex die has up to {most} sides either way")
        : places is < 0 or > MaxPlaces ? $"dice have up to {MaxPlaces} decimal places"
        : Math.Abs(sides * Math.Pow(10, places) - Math.Round(sides * Math.Pow(10, places))) > 1e-6 ? $"{sides} has more than {places} decimal places"
        : places > 0 && Math.Abs(sides) is 0 or 1 ? "a decimal die can't be exactly 0 or 1"
        : "";

    // a number of sides as written, and its decimal places as written (20.0 has 1, 20.05 has 2)
    private static bool TryNumber(string text, out double value, out int places)
    {
        places = text.Contains('.') ? text.Length - text.IndexOf('.') - 1 : 0;
        return double.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    // notation split at spaces, commas, pluses and minuses, except inside brackets (a complex die's, a group's); a minus
    // stays with what's after it, and a die's own (1d-6) or a test's isn't one. Signed: a plus or minus is before it
    private static List<(string Text, bool Signed)> Parts(string notation)
    {
        var parts = new List<(string, bool)>();
        var text = new System.Text.StringBuilder();
        var (signed, depth) = (false, 0);
        void End(bool next)
        {
            if (text.Length > 0) parts.Add((text.ToString(), signed));
            signed = next || (signed && text.Length == 0); // "d20 + 5"
            text.Clear();
        }
        foreach (var c in notation)
        {
            if (depth == 0 && (c is ',' || char.IsWhiteSpace(c)))
            {
                if (text.ToString() != "-") End(false); // "d20 - 5"
                continue;
            }
            if (depth == 0 && c == '+')
            {
                End(true);
                continue;
            }
            if (depth == 0 && c == '-' && !(text.Length > 0 && text[^1] is 'd' or 'D' or '<' or '>' or '=')) End(true);
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            text.Append(c);
        }
        End(false);
        return parts;
    }
}



/// <summary>One roll. Everything is optional: null keeps the dice widget's own (set ones become its own).</summary>
public sealed class DiceRoll
{
    /// <summary>What its queue row says (null: the binding's name).</summary>
    public string? Label { get; init; }

    /// <summary>Seconds the widget shows this roll before it throws the dice (0 to 60; null: the widget's Start Delay, which this becomes).</summary>
    public double? StartDelay { get; init; }

    /// <summary>The dice to roll, and the widget's from now on, e.g. <c>[6, 6, new Die(20, "#3366FF")]</c> or <c>Die.Parse("2d6 1d20")</c>.</summary>
    public IReadOnlyList<Die>? Dice { get; init; }

    /// <summary>How long they tumble before they settle (the speed: shorter is faster).</summary>
    public double? RollSeconds { get; init; }
    /// <summary>How long they stay once they've landed.</summary>
    public double? ShowSeconds { get; init; }
    /// <summary>Each die's size, in pixels on the board.</summary>
    public double? DieSize { get; init; }
    /// <summary>Like #E53935: the colour of dice without one of their own.</summary>
    public string? Color { get; init; }
    public string? NumberColor { get; init; }
    /// <summary>The board they roll around, in pixels (set the OBS source to the same size).</summary>
    public int? BoardWidth { get; init; }
    public int? BoardHeight { get; init; }
    /// <summary>Whether their total shows once they've landed (with more than one die).</summary>
    public bool? ShowTotal { get; init; }
    /// <summary>Inside Assets; "" for the built-in one. Hits are the dice bouncing off the table, the edges and each other.</summary>
    public string? HitSound { get; init; }
    public string? LandSound { get; init; }
    /// <summary>0 to 1 (0: silent).</summary>
    public double? HitVolume { get; init; }
    public double? LandVolume { get; init; }
    public string? OutputDevice { get; init; }

    /// <summary>Runs when its turn comes and the dice are thrown.</summary>
    public Func<Task>? WhenStarts { get; init; }
}



/// <summary>
/// How a roll ended, each die's number (in the order the dice were given; what it counts: a part die's share, a
/// taken-away one's minus its number, 0d ones left out) rerolls and extra dice right after the die they came from)
/// and their total (without the dropped ones, with the roll's plain numbers, counting instead of adding dice like 5d10>=8; empty and 0 unless it finished). Complex dice's real parts are in Rolls and Total, their imaginary parts in ImaginaryRolls (every die's,
/// 0 for the rest) and ImaginaryTotal; TotalText writes it out ("12 + 7i", or "12" with no complex dice).
/// </summary>
public sealed record DiceResult(RunOutcome Outcome, IReadOnlyList<double> Rolls, double Total)
{
    /// <summary>Each die's imaginary part, in the order the dice were given (empty with no complex dice).</summary>
    public IReadOnlyList<double> ImaginaryRolls { get; init; } = [];

    public double ImaginaryTotal { get; init; }

    /// <summary>Whether each of Rolls was dropped, so it isn't in the total: rerolled, not kept, not counted, the worse of advantage's two (empty when none were).</summary>
    public IReadOnlyList<bool> Dropped { get; init; } = [];

    /// <summary>The total as it's shown: "12 + 7i", "12 - 7i", or "12" with no complex dice.</summary>
    public string TotalText => ImaginaryRolls.Count == 0 ? Number(Total)
        : $"{Number(Total)} {(ImaginaryTotal < 0 ? "-" : "+")} {Number(Math.Abs(ImaginaryTotal))}i";

    private static string Number(double value) => Math.Round(value, Die.MaxPlaces).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
}



/// <summary>One alert. Everything is optional: null keeps the alert widget's own (set ones become its own).</summary>
public sealed class Alert
{
    public string? Label { get; init; }

    /// <summary>Seconds the widget shows this alert before it shows it (0 to 60; null: the widget's Start Delay, which this becomes).</summary>
    public double? StartDelay { get; init; }

    /// <summary>The text under the picture (lines wrap; "" for none).</summary>
    public string? Text { get; init; }

    /// <summary>An image, gif or video inside Assets ("" for none), <see cref="MediaWidth"/> wide.</summary>
    public string? File { get; init; }

    /// <summary>A sound to play instead of the video's own ("" for none: the video's sound, if it has one).</summary>
    public string? Sound { get; init; }

    /// <summary>How long it shows, fades included.</summary>
    public double? Seconds { get; init; }

    /// <summary>As long as its video instead of <see cref="Seconds"/> (fading out as the video ends).</summary>
    public bool? StretchToVideo { get; init; }

    public double? FadeInSeconds { get; init; }
    public double? FadeOutSeconds { get; init; }

    /// <summary>The picture's width, % of the widget's (5 to 100).</summary>
    public double? MediaWidth { get; init; }

    /// <summary>The text's size in pixels.</summary>
    public double? FontSize { get; init; }

    /// <summary>Like #FFFFFF.</summary>
    public string? TextColor { get; init; }

    /// <summary>0 to 1.</summary>
    public double? Volume { get; init; }
    public string? OutputDevice { get; init; }

    /// <summary>Runs when its turn comes and it starts showing.</summary>
    public Func<Task>? WhenStarts { get; init; }
}



/// <summary>
/// A clip to play: a random one from <see cref="Channel"/>, picked as the widget is set (or as set here, which becomes
/// its own), or the one <see cref="Url"/> is a link to. Give one of the two.
/// </summary>
public sealed class ClipPlay
{
    /// <summary>The channel to take a random clip from.</summary>
    public string? Channel { get; init; }

    /// <summary>
    /// A clip's link (clips.twitch.tv/... or twitch.tv/channel/clip/...): plays that clip, whatever its length.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>What its queue row says (null: the channel's name).</summary>
    public string? Label { get; init; }

    /// <summary>Seconds the widget shows this clip before it plays it (0 to 60; null: the widget's Start Delay, which this becomes).</summary>
    public double? StartDelay { get; init; }

    /// <summary>Clips longer than this aren't picked (0: any length).</summary>
    public double? MaxSeconds { get; init; }

    /// <summary>A clip is picked from this many of the channel's most viewed (1 to 100).</summary>
    public int? Top { get; init; }

    /// <summary>Gets the clip when its turn comes and it starts playing.</summary>
    public Func<TwitchClip, Task>? WhenStarts { get; init; }
}



/// <summary>How a clip ended, and the clip (null when the channel had none that fit, or the widget is off).</summary>
public sealed record ClipResult(RunOutcome Outcome, TwitchClip? Clip);



/// <summary>An image party item's size (pixels wide) and speed (pixels a second), null: 200; and how many seconds it
/// stays, null: until it's removed.</summary>
public sealed record PartyLook(double? Size = null, double? Speed = null, double? Seconds = null);



/// <summary>Changes to an image party's own settings: only the ones that aren't null.</summary>
public sealed class PartyChanges
{
    /// <summary>Every item's speed times this (0 to 20).</summary>
    public double? SpeedMultiplier { get; init; }
    /// <summary>Every item's size times this (0.05 to 20).</summary>
    public double? SizeMultiplier { get; init; }
    /// <summary>0: mirror bounces, 1: random ones.</summary>
    public double? Randomness { get; init; }
}



/// <summary>
/// Where a widget's box is on its canvas, in the canvas's pixels: its top left corner (before it's turned), its size,
/// its turn (degrees clockwise round its middle, -180 to 180), whether it fills its canvas (then it's drawn over the whole
/// canvas, unturned; the rest is kept for when it stops), and its canvas's name.
/// </summary>
public sealed record WidgetPlacement(double X, double Y, double Width, double Height, double Rotation, bool FillsCanvas, string Canvas);



/// <summary>Changes to a widget's box: only the ones that aren't null.</summary>
public sealed class PlacementChanges
{
    public double? X { get; init; }
    public double? Y { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }
    /// <summary>Degrees clockwise round its middle.</summary>
    public double? Rotation { get; init; }
    public bool? FillsCanvas { get; init; }
}
