using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.CSharp.Background;
using StreamAssist.Components.Widgets.Background;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Persistence;
using StreamAssist.Scripting;
using StreamAssist.Scripting.Runtime;
using StreamAssist.Shell;
using StreamAssist.Core.Utilities;
using PlinkoMode = StreamAssist.Components.Widgets.Model.PlinkoMode;
using PlinkoResult = StreamAssist.Scripting.PlinkoResult;

namespace StreamAssist.Components.CSharp.Api;



// IWidgets: widgets by name in the widgets config in use (the model refuses unknown ones, with why). A queued spin,
// drop, alert or clip is a task finished when it ends (whatever way); a script's WhenStarts / WhenEachLands run in the
// background as part of its run, their failures logged. Its queue row's label is the script's own, or its binding's
// name. Blocks use the overloads with plain callbacks
public sealed class WidgetsScriptApi(TriggerContext context) : ScriptApiPart(context), IWidgets
{
    public void SetVisible(string widget, Switch change) => UiThread.Run(() =>
    {
        var found = Find<WidgetModel>(widget, null);
        found.SetIsHidden(change switch { Switch.On => false, Switch.Off => true, _ => !found.IsHidden });
    });



    public Task<int> RefreshInObsAsync() => UiThread.RunAsync<int>(async () =>
    {
        var obs = Need(GlobalContext.ObsManager, "obs");
        var port = Need(GlobalContext.WidgetsComponentModel, "widgets").Port;
        var (ok, count) = await obs.TryRefreshBrowserSourcesAsync("refresh widgets in obs", url => WidgetManager.IsCanvasUrl(port, url));
        if (!ok) throw Logged("not refreshed");
        return count;
    });



    // placement



    public WidgetPlacement GetPlacement(string widget, string region = "") => UiThread.Run<WidgetPlacement>(() =>
    {
        var found = Find<WidgetModel>(widget, null);
        var box = found.BoxOf(Region(found, region));
        return new(box.X, box.Y, box.Width, box.Height, box.Rotation, box.FillsCanvas, Config().CanvasOf(found)?.Name ?? "");
    });



    public void SetPlacement(string widget, PlacementChanges changes, string region = "") => UiThread.Run(() =>
    {
        var found = Find<WidgetModel>(widget, null);
        var index = Region(found, region);
        var box = found.BoxOf(index);
        var changed = new WidgetBox(changes.X ?? box.X, changes.Y ?? box.Y, changes.Width ?? box.Width, changes.Height ?? box.Height,
            changes.Rotation ?? box.Rotation, changes.FillsCanvas ?? box.FillsCanvas);
        if (changed.Problem() is { Length: > 0 } problem) throw Error(problem);
        found.TrySetBox(index, changed);
    });



    // a widget's region by name, empty: its first
    private int Region(WidgetModel widget, string region)
    {
        if (region.Trim() == "") return 0;
        var index = widget.RegionIndex(region);
        if (index < 0)
            throw Error(widget.RegionCount == 1 ? $"widget '{widget.Name}' has only one region" : $"widget '{widget.Name}' has no region '{region.Trim()}' ({string.Join(", ", widget.RegionNames)})");
        return index;
    }



    public void MoveToCanvas(string widget, string canvas) => UiThread.Run(() =>
    {
        var found = Find<WidgetModel>(widget, null);
        var config = Config();
        var to = config.FindCanvas(canvas) ?? throw Error($"no canvas '{canvas.Trim()}'");
        if (!config.TryMoveWidget(found, to, 0)) throw Logged("not moved");
    });



    public void SetCanvasOn(string canvas, Switch change) => UiThread.Run(() =>
    {
        var found = Config().FindCanvas(canvas) ?? throw Error($"no canvas '{canvas.Trim()}'");
        found.SetIsDisabled(change switch { Switch.On => false, Switch.Off => true, _ => !found.IsDisabled });
    });



    // queues



    public bool IsRunning(string widget) => UiThread.Run<bool>(() => FindQueue(widget).IsRunning);

    public int CountQueued(string widget) => UiThread.Run<int>(() => FindQueue(widget).Waiting.Count);

    public void Skip(string widget) => UiThread.Run(() => FindQueue(widget).Skip());

    public void ClearQueue(string widget) => UiThread.Run(() => FindQueue(widget).Clear());

    public void SetPaused(string widget, bool paused) => UiThread.Run(() => FindQueue(widget).SetIsPaused(paused));



    // a run's Start Delay becomes its widget's (null: as it is), before it's queued
    private void SetStartDelay(string widget, double? seconds)
    {
        if (seconds is not { } delay) return;
        UiThread.Run(() =>
        {
            if (!FindQueue(widget).TrySetStartSeconds(delay)) throw Logged("not queued");
        });
    }

    public bool IsPaused(string widget) => UiThread.Run<bool>(() => FindQueue(widget).IsPaused);



    // wheels



    public async Task<WheelResult> SpinWheelAsync(string wheel, WheelSpin? spin = null)
    {
        var changes = spin == null ? null : new WheelChanges(Options(spin.Options), spin.SpinSeconds, spin.WinnerSeconds,
            spin.TickSound, spin.WinSound, spin.TickVolume, spin.WinVolume, spin.OutputDevice);
        SetStartDelay(wheel, spin?.StartDelay);
        var starts = spin?.WhenStarts == null ? null : Later($"wheel '{wheel.Trim()}' when starts", spin.WhenStarts);
        var (outcome, winner) = await Ended<string>(done => SpinWheel(wheel, changes, spin?.Label ?? DefaultLabel, starts, done));
        return new(outcome, winner);
    }



    // for blocks too: queued with these changes, ended gets how it ended and its winner (on the UI thread). Gives
    // whether it was queued (false: the wheel is off)
    public bool SpinWheel(string wheel, WheelChanges? changes, string label, Action? starts, Action<RunOutcome, string> ended) => UiThread.Run<bool>(() =>
    {
        WheelRun? run = null;
        run = Find<WheelWidget>(wheel, WidgetKind.Wheel).TryQueueSpin(changes, label, out var error, starts, outcome => ended(outcome, run?.Winner ?? ""));
        if (error != "") throw Error(error);
        return run != null;
    });



    public void AddWheelOption(string wheel, string option, double weight = 1, string color = "") => UiThread.Run(() =>
    {
        if (!Find<WheelWidget>(wheel, WidgetKind.Wheel).TryAddOption(option, weight, color)) throw Logged("option not added");
    });



    public void RemoveWheelOption(string wheel, string option) => UiThread.Run(() =>
    {
        if (!Find<WheelWidget>(wheel, WidgetKind.Wheel).TryRemoveOption(option)) throw Logged("option not removed");
    });



    public void ClearWheel(string wheel) => UiThread.Run(() => Find<WheelWidget>(wheel, WidgetKind.Wheel).ClearOptions());

    public IReadOnlyList<string> GetWheelOptions(string wheel) => UiThread.Run<IReadOnlyList<string>>(() => Find<WheelWidget>(wheel, WidgetKind.Wheel).FilledOptions.Select(o => o.Text).ToList());

    public string GetWheelWinner(string wheel) => UiThread.Run<string>(() => Find<WheelWidget>(wheel, WidgetKind.Wheel).LastWinner);



    // plinko



    public async Task<PlinkoResult> DropPlinkoAsync(string plinko, PlinkoDrop? drop = null)
    {
        drop ??= new PlinkoDrop();
        var changes = new PlinkoChanges(Options(drop.Buckets), drop.Rows, drop.Gravity, drop.Bounciness, drop.BallsCollide, drop.DropTempo,
            drop.ResultSeconds, drop.Mode is { } mode ? (PlinkoMode?)(PlinkoMode)(int)mode : null, drop.PinSound, drop.WinSound, drop.PinVolume, drop.WinVolume, drop.OutputDevice);
        SetStartDelay(plinko, drop.StartDelay);
        var name = plinko.Trim();
        var starts = drop.WhenStarts == null ? null : Later($"plinko '{name}' when starts", drop.WhenStarts);
        var lands = drop.WhenEachLands == null ? null : Later($"plinko '{name}' when each lands", drop.WhenEachLands);
        var (outcome, (buckets, result)) = await Ended<(IReadOnlyList<string>, string)>(done =>
            DropPlinko(plinko, drop.Balls, changes, drop.Label ?? DefaultLabel, starts, lands, done));
        return new(outcome, buckets, result);
    }



    // for blocks too: ended gets how it ended, every bucket (landing order) and the result (on the UI thread). Gives
    // whether it was queued (false: the board is off)
    public bool DropPlinko(string plinko, int balls, PlinkoChanges? changes, string label, Action? starts, Action<string, int>? lands,
        Action<RunOutcome, (IReadOnlyList<string> Buckets, string Result)> ended) => UiThread.Run<bool>(() =>
    {
        PlinkoRun? run = null;
        run = Find<PlinkoWidget>(plinko, WidgetKind.Plinko).TryQueueDrop(balls, changes, label, out var error, starts,
            outcome => ended(outcome, outcome == RunOutcome.Finished && run != null ? (run.Buckets.ToList(), run.Result) : (Array.Empty<string>(), "")), lands);
        if (error != "") throw Error(error);
        return run != null;
    });



    public PlinkoResult GetPlinkoResult(string plinko) => UiThread.Run<PlinkoResult>(() =>
    {
        var found = Find<PlinkoWidget>(plinko, WidgetKind.Plinko);
        return new(RunOutcome.Finished, found.LastResults.ToList(), found.LastResult);
    });



    // dice



    public async Task<DiceResult> RollDiceAsync(string dice, DiceRoll? roll = null)
    {
        var changes = roll == null ? null : new DiceChanges(
            roll.Dice?.Select(DieData.From).ToList(),
            roll.RollSeconds, roll.ShowSeconds, roll.DieSize, roll.Color, roll.NumberColor, roll.BoardWidth, roll.BoardHeight, roll.ShowTotal,
            roll.HitSound, roll.LandSound, roll.HitVolume, roll.LandVolume, roll.OutputDevice);
        SetStartDelay(dice, roll?.StartDelay);
        var starts = roll?.WhenStarts == null ? null : Later($"dice '{dice.Trim()}' when starts", roll.WhenStarts);
        var (outcome, result) = await Ended<DiceResult?>(done => RollDice(dice, changes, roll?.Label ?? DefaultLabel, starts, done));
        return result ?? new(outcome, [], 0); // ignored (the widget is off): none
    }



    // ended gets how it ended and its result (each die's number and the totals, empty unless it finished; on the UI
    // thread). Gives whether it was queued (false: the widget is off)
    public bool RollDice(string dice, DiceChanges? changes, string label, Action? starts, Action<RunOutcome, DiceResult?> ended) => UiThread.Run<bool>(() =>
    {
        DiceRun? run = null;
        run = Find<DiceWidget>(dice, WidgetKind.Dice).TryQueueRoll(changes, label, out var error, starts,
            outcome => ended(outcome, run?.ResultFor(outcome)));
        if (error != "") throw Error(error);
        return run != null;
    });



    public DiceResult GetDiceResult(string dice) => UiThread.Run<DiceResult>(() =>
    {
        var found = Find<DiceWidget>(dice, WidgetKind.Dice);
        return found.LastResult;
    });



    // alerts



    public async Task<RunOutcome> ShowAlertAsync(string alert, Alert? show = null)
    {
        var changes = show == null ? null : new AlertChanges(show.File, show.Text, show.Sound, show.Seconds, show.StretchToVideo,
            show.FadeInSeconds, show.FadeOutSeconds, show.MediaWidth, show.FontSize, show.TextColor, show.Volume, show.OutputDevice);
        SetStartDelay(alert, show?.StartDelay);
        var starts = show?.WhenStarts == null ? null : Later($"alert '{alert.Trim()}' when starts", show.WhenStarts);
        var (outcome, _) = await Ended<bool>(done => UiThread.Run<bool>(() =>
        {
            var widget = Find<AlertWidget>(alert, WidgetKind.Alert);
            if (changes != null) CheckFiles(changes.File, changes.Sound);
            var run = widget.TryQueueAlert(changes, show?.Label ?? DefaultLabel, out var error, starts, o => done(o, true));
            if (error != "") throw Error(error);
            return run != null;
        }));
        return outcome;
    }



    // clips



    public async Task<ClipResult> PlayClipAsync(string clipWidget, ClipPlay play)
    {
        var changes = new ClipChanges(play.MaxSeconds, play.Top);
        SetStartDelay(clipWidget, play.StartDelay);
        var starts = play.WhenStarts;
        var whenStarts = starts == null ? null : Later<TwitchClip>($"clip '{clipWidget.Trim()}' when starts", starts);

        ClipInfo? picked = null;
        var (outcome, _) = await Ended<bool>(async done =>
        {
            var (clip, _) = await UiThread.RunAsync(() => PlayClipHereAsync(clipWidget, play.Channel, play.Url, changes, play.Label ?? "",
                whenStarts == null ? null : info => whenStarts(Clip(info)), o => done(o, true)));
            picked = clip;
            return clip != null;
        });
        return new(outcome, picked == null ? null : Clip(picked));
    }



    // for blocks too: the clip (null: none fit, or the widget is off) and the channel's display name ("" while it's
    // off); ended runs on the UI thread
    public Task<(ClipInfo? Clip, string Channel)> PlayClipAsync(string clipWidget, string channel, ClipChanges? changes, string label,
        Action<ClipInfo>? starts, Action<RunOutcome> ended) =>
        UiThread.RunAsync(() => PlayClipHereAsync(clipWidget, channel, null, changes, label, starts, ended));



    // a random clip of channel, or the clip url is a link to (one or the other)
    private async Task<(ClipInfo? Clip, string Channel)> PlayClipHereAsync(string clipWidget, string? channel, string? url, ClipChanges? changes,
        string label, Action<ClipInfo>? starts, Action<RunOutcome> ended)
    {
        var widget = Find<ClipWidget>(clipWidget, WidgetKind.Clip);
        if (widget.IsDisabled) return (null, "");

        var login = channel?.Trim().TrimStart('@') ?? "";
        var link = url?.Trim() ?? "";
        if (login == "" && link == "") throw Error("no channel or clip link");
        if (login != "" && link != "") throw Error("a channel or a clip link, not both");
        var clipId = link == "" ? null : ClipPicker.ClipIdOf(link) ?? throw Error($"'{link}' isn't a twitch clip link");
        if (changes != null)
        {
            if (widget.CheckChanges(changes) is { Length: > 0 } bad) throw Error(bad);
            widget.Apply(changes);
        }
        var chatbot = Need(GlobalContext.ChatbotManager, "chatbot");

        bool ok;
        ClipInfo? clip;
        string name;
        if (clipId != null)
        {
            (ok, clip) = await ClipPicker.TryFindAsync(chatbot, clipId, Token);
            name = clip?.Channel ?? "";
        }
        else (ok, clip, name) = await ClipPicker.TryPickAsync(chatbot, widget, login, Token);
        if (!ok) throw Logged(clipId != null ? "clip not read" : "clips not read");
        if (clip == null || widget.TryQueueClip(clip, label, starts == null ? null : () => starts(clip), ended) == null) return (null, name);
        return (clip, name);
    }



    // image party



    public void AddImage(string party, string file, double? seconds = null, double? size = null, double? speed = null) =>
        AddLooks(party, file, [(seconds, size, speed)]);



    public void AddImages(string party, string file, int count, double? seconds = null, double? size = null, double? speed = null) =>
        AddImages(party, file, count, () => new PartyLook(size, speed, seconds));



    // each copy's look is asked for here, on the run's thread (it's the script's own code, never run on the app's)
    public void AddImages(string party, string file, int count, Func<PartyLook> look)
    {
        if (count < 1) throw Error($"{count} copies, it's 1 or more");
        if (count > ImagePartyWidget.MaxItems) throw Error($"{count} copies, it's at most {ImagePartyWidget.MaxItems}");

        var looks = new List<(double?, double?, double?)>(count);
        for (var i = 0; i < count; i++)
        {
            var chosen = look() ?? new PartyLook();
            looks.Add((chosen.Seconds, chosen.Size, chosen.Speed));
        }
        AddLooks(party, file, looks);
    }



    private void AddLooks(string party, string file, IReadOnlyList<(double? Seconds, double? Size, double? Speed)> looks) => UiThread.Run(() =>
    {
        var found = Find<ImagePartyWidget>(party, WidgetKind.ImageParty);
        CheckFiles(file.Trim() == "" ? null : file, null);
        if (found.CheckItems(file, looks) is { Length: > 0 } error) throw Error(error);
        found.TryAddItems(file, looks);
    });



    public void RemoveImages(string party, string file) => UiThread.Run(() =>
    {
        if (!Find<ImagePartyWidget>(party, WidgetKind.ImageParty).TryRemoveItems(file)) throw Logged("image not removed");
    });



    public void ClearParty(string party) => UiThread.Run(() => Find<ImagePartyWidget>(party, WidgetKind.ImageParty).ClearItems());



    public void SetParty(string party, PartyChanges changes) => UiThread.Run(() =>
    {
        var found = Find<ImagePartyWidget>(party, WidgetKind.ImageParty);
        if (changes.SpeedMultiplier is { } speed && !found.TrySetSpeedMultiplier(speed)) throw Logged("speed multiplier not set");
        if (changes.SizeMultiplier is { } size && !found.TrySetSizeMultiplier(size)) throw Logged("size multiplier not set");
        if (changes.Randomness is { } randomness && !found.TrySetRandomness(randomness)) throw Logged("randomness not set");
    });



    // mic bounce



    public void SetBounceHeight(string bounce, double pixels) => UiThread.Run(() =>
    {
        if (!Find<MicBounceWidget>(bounce, WidgetKind.MicBounce).TrySetHeight(pixels)) throw Logged("height not set");
    });



    public void SetBounceImage(string bounce, string file, bool talking = false) => UiThread.Run(() =>
    {
        var found = Find<MicBounceWidget>(bounce, WidgetKind.MicBounce);
        if (talking) found.SetTalkingImage(file);
        else found.SetIdleImage(file);
    });



    // meter



    public int ChangeMeter(string meter, int by) => UiThread.Run<int>(() => Find<MeterWidget>(meter, WidgetKind.Meter).ChangeLevel(by));



    public void SetMeter(string meter, int level) => UiThread.Run(() =>
    {
        if (!Find<MeterWidget>(meter, WidgetKind.Meter).TrySetLevel(level)) throw Logged("level not set");
    });



    public int GetMeter(string meter) => UiThread.Run<int>(() => Find<MeterWidget>(meter, WidgetKind.Meter).Level);



    // helpers



    // what a queue row says when the script didn't say: its binding's name
    private static string DefaultLabel => ScriptGuard.Current?.Title is { Length: > 0 } title ? title : "Script";



    // queues one (queue gets the callback for when it ends, gives whether it queued) and waits for it to end: right away
    // (Ignored) if it didn't queue; stopped with the run (the queued one carries on)
    private Task<(RunOutcome Outcome, T Value)> Ended<T>(Func<Action<RunOutcome, T>, bool> queue) =>
        Ended<T>(done => Task.FromResult(queue(done)));

    private async Task<(RunOutcome Outcome, T Value)> Ended<T>(Func<Action<RunOutcome, T>, Task<bool>> queue)
    {
        var ended = new TaskCompletionSource<(RunOutcome, T)>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!await queue((outcome, value) => ended.TrySetResult((outcome, value)))) return (RunOutcome.Ignored, default!);
        return await ended.Task.WaitAsync(Token);
    }



    private static List<WidgetOptionData>? Options(IReadOnlyList<Choice>? choices) =>
        choices?.Select(c => new WidgetOptionData { Text = c.Text ?? "", Weight = c.Weight, Color = c.Color ?? "", Label = c.Label ?? "" }).ToList();



    private static TwitchClip Clip(ClipInfo clip) => new(clip.Id, clip.Url, clip.Title, clip.Channel, clip.Seconds, clip.Thumbnail, 0);



    // files a request names must be inside Assets and there (null or empty: none named)
    private static void CheckFiles(params string?[] files)
    {
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file)) continue;
            var path = file.Trim();
            if (!AppPaths.TryResolveAsset(path, out var full, out var pathError)) throw Error(pathError);
            if (!File.Exists(full)) throw Error($"no file '{path}' in assets");
        }
    }



    private static QueueWidget FindQueue(string name)
    {
        var found = Find<WidgetModel>(name, null);
        return found as QueueWidget ?? throw Error($"widget '{found.Name}' has no queue (wheels, plinko, dice, alerts and clips do)");
    }



    private static WidgetsConfigModel Config() =>
        Need(GlobalContext.WidgetsComponentModel, "widgets").Config ?? throw Error("no widgets config");



    private static T Find<T>(string name, WidgetKind? kind) where T : WidgetModel
    {
        var widgets = Need(GlobalContext.WidgetsComponentModel, "widgets");
        return widgets.TryFindWidget(name, kind, out var widget, out var error) ? (T)widget : throw Error(error);
    }
}
