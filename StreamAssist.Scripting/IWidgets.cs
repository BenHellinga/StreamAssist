using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// The widgets drawn on stream (the Widgets tab), found by name in the widgets config in use. An unknown widget, or
/// one of another kind, is an error (a <see cref="StreamAssistException"/>). Files are inside Assets (e.g. "Images/hat.png").
/// <para>
/// Wheels, plinko boards, alerts and clips are queues: each spin, drop, alert or clip waits its turn, and its task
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
    /// Reloads every OBS browser source showing a widget (OBS's "Refresh cache of current page" button), e.g. after
    /// OBS was opened before the app: OBS never retries a page that failed to load. Gives how many were reloaded.
    /// </summary>
    Task<int> RefreshInObsAsync();



    // queues: wheels, plinko boards, alerts, clips



    /// <summary>Whether a wheel, plinko board, alert or clip widget has one running now (spinning, dropping, showing, playing).</summary>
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



    // alerts



    /// <summary>
    /// Queues an alert: an image, gif or video with text under it, faded in and out, for its time (or as long as its
    /// video with <see cref="Alert.StretchToVideo"/>). Its sound (the video's own, or <see cref="Alert.Sound"/>) is played
    /// by the app, fading with it. Finishes once it has gone.
    /// </summary>
    Task<RunOutcome> ShowAlertAsync(string alert, Alert? show = null);



    // clips



    /// <summary>
    /// Queues a random clip of a channel (one of its most viewed that fits the widget's settings) and finishes once it
    /// has played. <see cref="ClipResult.Clip"/> is null when the channel has none that fit.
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



/// <summary>A wheel option or plinko bucket: its text, weight (how likely, how wide) and colour (#FF8800, empty: the next one). A plain string works too.</summary>
public sealed record Choice(string Text, double Weight = 1, string Color = "")
{
    public static implicit operator Choice(string text) => new(text);
}



/// <summary>One spin. Everything is optional: null keeps the wheel's own (set ones become the wheel's).</summary>
public sealed class WheelSpin
{
    /// <summary>What its queue row says (null: the binding's name).</summary>
    public string? Label { get; init; }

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
    /// <summary>How long the result shows.</summary>
    public double? ResultSeconds { get; init; }
    public PlinkoMode? Mode { get; init; }
    public string? PinSound { get; init; }
    public string? WinSound { get; init; }
    public double? PinVolume { get; init; }
    public double? WinVolume { get; init; }
    public string? OutputDevice { get; init; }

    /// <summary>Runs when its turn comes and the first ball drops.</summary>
    public Func<Task>? WhenStarts { get; init; }

    /// <summary>Gets each ball's bucket and its number (from 1) as it lands.</summary>
    public Func<string, int, Task>? WhenEachLands { get; init; }
}



/// <summary>A drop's buckets in the order they landed, and its result (both empty unless it finished).</summary>
public sealed record PlinkoResult(RunOutcome Outcome, IReadOnlyList<string> Buckets, string Result);



/// <summary>One alert. Everything is optional: null keeps the alert widget's own (set ones become its own).</summary>
public sealed class Alert
{
    public string? Label { get; init; }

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



/// <summary>A clip to play: from <see cref="Channel"/>, picked as the widget is set (or as set here, which becomes its own).</summary>
public sealed class ClipPlay
{
    /// <summary>The channel to take a random clip from.</summary>
    public required string Channel { get; init; }

    /// <summary>What its queue row says (null: the channel's name).</summary>
    public string? Label { get; init; }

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
    /// <summary>The screen they bounce around (set the OBS source to the same size).</summary>
    public int? CanvasWidth { get; init; }
    public int? CanvasHeight { get; init; }
}
