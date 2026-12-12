using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Model;



// a Twitch clip to play: its id (for Twitch's embedded player), link, title, channel's display name, length in seconds
// and a still of it (its thumbnail's address, "" for none: the box's preview shows it while it plays)
public sealed record ClipInfo(string Id, string Url, string Title, string Channel, double Seconds, string Thumbnail = "");



// one queued clip: the clip picked for it (when it was asked for), its row's label the channel's name unless the
// caller gave one
public sealed class ClipRun(string label, ClipInfo clip) : WidgetRun(label)
{
    public ClipInfo Clip { get; } = clip;
}



// what a clip request changes on its widget first (null: as it is): these become the box's settings. MaxClipSeconds 0
// means any length
public sealed record ClipChanges(double? MaxClipSeconds = null, int? TopClips = null);



// plays Twitch clips on stream (a script, the Play Clip block, or its box's Add to Queue picks a random one from a channel,
// e.g. a shoutout's): its page shows Twitch's own clip player, with sound, for the clip's length (plus a moment for the
// player to load). Clips are queued and play in turn; its box lists them (skip, remove one, clear). Its settings are
// saved; the queue only lives while the app runs. The WidgetManager times each clip (Finish) and fetches the clips its
// box asks for (ClipRequested), its pages show them
public sealed class ClipWidget : QueueWidget
{
    // constants



    public const double LoadSeconds = 1.5; // Twitch's player takes a moment to start: the clip shows this much longer
    public const double MaxSeconds = 600;
    public const int MaxTopClips = 100; // Twitch gives at most 100 clips in one go



    // private



    private double? _maxClipSeconds; // clips longer than this aren't picked, null: any length
    private int _topClips; // a clip is picked from this many of the most viewed (of those short enough)
    private ClipInfo? _lastClip;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.Clip;
    [JsonIgnore] protected override (double Width, double Height, bool FillsCanvas) NewBox => (960, 540, false);
    [JsonIgnore] public double? MaxClipSeconds => _maxClipSeconds;
    [JsonIgnore] public int TopClips => _topClips;
    [JsonIgnore] public ClipRun? Playing => Current as ClipRun; // null while nothing plays
    [JsonIgnore] public bool IsPlaying => IsRunning;
    [JsonIgnore] public ClipInfo? LastClip => _lastClip; // the last one played this session
    [JsonIgnore] public override bool PausesRuns => false; // Twitch's player can't be paused from here: paused, only the queue waits



    // json



    [JsonInclude] [JsonPropertyName("maxClipSeconds")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private double? JsonMaxClipSeconds
    {
        get => _maxClipSeconds;
        set => _maxClipSeconds = value is > 0 and <= MaxSeconds ? value : null;
    }

    [JsonInclude] [JsonPropertyName("topClips")]
    private int JsonTopClips
    {
        get => _topClips;
        set => _topClips = value is >= 1 and <= MaxTopClips ? value : MaxTopClips;
    }



    // events



    public event Action<ClipWidget, string>? ClipRequested; // its box asked for a clip of this channel (the WidgetManager fetches one)



    // constructor



    public ClipWidget()
    {
        _maxClipSeconds = null;
        _topClips = MaxTopClips;
        _lastClip = null;
    }



    // public api: settings



    // null: any length
    public bool TrySetMaxClipSeconds(double? seconds)
    {
        if (seconds is not null and not (> 0 and <= MaxSeconds))
        {
            AppLog.WriteError($"can't set clip max length to {seconds}, it's above 0 and up to {MaxSeconds} seconds (empty: any length)");
            return false;
        }

        if (seconds != _maxClipSeconds)
        {
            _maxClipSeconds = seconds;
            RaiseSettingsChanged();
        }
        return true;
    }



    public bool TrySetTopClips(int top)
    {
        if (top is < 1 or > MaxTopClips)
        {
            AppLog.WriteError($"can't set clip top to {top}, it's 1 to {MaxTopClips}");
            return false;
        }

        if (top != _topClips)
        {
            _topClips = top;
            RaiseSettingsChanged();
        }
        return true;
    }



    // whether a clip is short enough to be picked
    public bool Allows(ClipInfo clip) => _maxClipSeconds is not { } max || clip.Seconds <= max;



    // what's wrong with a request's changes ("" if nothing), then made the widget's own
    public string CheckChanges(ClipChanges changes) =>
        changes.MaxClipSeconds is { } max && !(max >= 0 && max <= MaxSeconds) ? $"max length {max} isn't 0 (any) to {MaxSeconds} seconds"
        : changes.TopClips is { } top && top is < 1 or > MaxTopClips ? $"top {top} isn't 1 to {MaxTopClips}" : "";



    public void Apply(ClipChanges changes)
    {
        if (changes.MaxClipSeconds is { } max) TrySetMaxClipSeconds(max == 0 ? null : max);
        if (changes.TopClips is { } top) TrySetTopClips(top);
    }



    // public api: playing



    // its box's Add to Queue: a random clip of that channel, fetched by the WidgetManager, then queued
    public bool TryRequestClip(string channel)
    {
        var name = channel.Trim().TrimStart('@');
        if (name == "")
        {
            AppLog.WriteError($"can't play a clip on '{Name}', no channel");
            return false;
        }

        if (IsDisabled) return false;
        ClipRequested?.Invoke(this, name);
        return true;
    }



    // queued (playing now if nothing is). Null (quietly nothing) while it's off. An empty label is the channel's name
    public ClipRun? TryQueueClip(ClipInfo clip, string label, Action? whenStarts = null, Action<RunOutcome>? whenEnds = null)
    {
        var run = new ClipRun(label.Trim() == "" ? clip.Channel : label, clip) { WhenStarts = whenStarts, WhenEnds = whenEnds };
        return TryQueue(run) ? run : null;
    }



    protected override void OnRunStarting(WidgetRun run)
    {
        if (run is ClipRun clip) _lastClip = clip.Clip;
    }
}
