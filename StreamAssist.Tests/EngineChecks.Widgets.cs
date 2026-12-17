using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using StreamAssist.Components.Blocks.Containers;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Widgets.Actions;
using StreamAssist.Components.Widgets.Background;
using StreamAssist.Components.Widgets.Conditions;
using StreamAssist.Components.Widgets.Containers;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Components.Widgets.Values;
using StreamAssist.Components.CSharp.Api;
using StreamAssist.Scripting;
using PlinkoMode = StreamAssist.Components.Widgets.Model.PlinkoMode;

namespace StreamAssist.Tests;



// engine checks: the Widgets tab: wheels (options, weights, queued spins and their ticks), plinko, clips, alerts, image
// parties, mic bounce's curve, saving, the widget server, the widget blocks and the C# API; and the block lists' subgroups
internal static partial class EngineChecks
{
    // ---- widgets: a wheel's options and spins, mic bounce's curve, saving them ----
    private static void WidgetModels()
    {
        var wheel = new WheelWidget();
        Check("wheel: starts with just the empty row, which already has the next colour", wheel.Options.Count == 1 && wheel.FilledOptions.Count == 0
            && wheel.Options[0].Color == WheelWidget.Palette[0]);

        wheel.TryAddOption("Hydrate");
        wheel.TryAddOption("Squats", 3, "#00ff00");
        var added = wheel.TryAddOption("hydrate");
        Check("wheel: options added in order with colours, the same text again is left alone", added && wheel.FilledOptions.Select(o => o.Text).SequenceEqual(["Hydrate", "Squats"])
            && wheel.FilledOptions[0].Color == WheelWidget.Palette[0] && wheel.FilledOptions[1].Color == "#00FF00" && wheel.FilledOptions[1].Weight == 3
            && wheel.Options.Count == 3);
        Check("wheel: a bad weight or colour is refused", !wheel.TryAddOption("X", 0) && !wheel.TryAddOption("X", 1, "orange") && wheel.FilledOptions.Count == 2);

        var slices = WheelWidget.Slices(wheel.FilledOptions);
        Check("wheel: slices are as wide as their weight, clockwise from the top", slices.Count == 2 && slices[0].Start == 0
            && Math.Abs(slices[0].End - 90) < 1e-9 && Math.Abs(slices[1].End - 360) < 1e-9);

        // a spin lands with its winner under the pointer (the pointer reads the slice at -rotation)
        var landed = true;
        var winners = new HashSet<string>();
        for (var i = 0; i < 200; i++)
        {
            var w = new WheelWidget();
            w.TryAddOption("A");
            w.TryAddOption("B", 3);
            RunOutcome? ended = null;
            var run = w.TryQueueSpin(null, "Test", out _, whenEnds: o => ended = o)!;
            var spin = run.Motion!;
            var at = ((-spin.To % 360) + 360) % 360;
            var slice = spin.Slices[spin.WinnerIndex];
            landed &= at > slice.Start && at < slice.End && spin.To > spin.From + 3 * 360 && w.IsSpinning;
            w.Land(run);
            landed &= !w.IsSpinning && w.IsRunning && run.Winner == spin.Winner && w.LastWinner == spin.Winner && ended == null;
            w.Finish(run);
            landed &= ended == RunOutcome.Finished && !w.IsRunning;
            winners.Add(spin.Winner);
        }
        Check("wheel: a spin turns a few times and lands inside its winner's slice, shows it, then it's finished", landed && winners.SetEquals(["A", "B"]));

        // the queue: spins wait their turn, each with the wheel as it was when queued
        var busy = new WheelWidget();
        busy.TryAddOption("A");
        var outcomes = new List<(string, RunOutcome)>();
        Action<RunOutcome> Note(string label) => o => outcomes.Add((label, o));
        var first = busy.TryQueueSpin(null, "First", out _, whenEnds: Note("First"))!;
        var second = busy.TryQueueSpin(null, "Second", out _, whenEnds: Note("Second"))!;
        Check("wheel: a spin queued while one runs waits its turn, with its label", busy.Current == first && busy.Waiting.SequenceEqual([second])
            && second.Label == "Second" && !second.IsRunning && busy.Runs.Count == 2);
        Check("wheel: no options is an error", new WheelWidget().TryQueueSpin(null, "", out var none) == null && none != "");

        var ticks = WheelWidget.TickTimes(first.Motion!, TimeSpan.FromMilliseconds(45));
        Check("wheel: ticks come faster at first and slow down, never closer than the gap", ticks.Count > 3
            && ticks.Zip(ticks.Skip(1)).All(p => p.Second - p.First >= TimeSpan.FromMilliseconds(45))
            && ticks[^1] - ticks[^2] > ticks[1] - ticks[0] && ticks[^1] <= first.Motion!.Length);

        var changed = busy.TryQueueSpin(new WheelChanges([new() { Text = "X", Weight = 2 }, new() { Text = "Y" }, new() { Text = "x" }], SpinSeconds: 3), "Changed", out _, whenEnds: Note("Changed"))!;
        Check("wheel: a spin's changes become the wheel's own (the same text twice once), the spins before it keep theirs", busy.FilledOptions.Select(o => o.Text).SequenceEqual(["X", "Y"])
            && busy.SpinSeconds == 3 && changed.Slices.Select(sl => sl.Text).SequenceEqual(["X", "Y"]) && second.Slices.Single().Text == "A" && first.Motion!.Slices.Single().Text == "A");
        var refused = busy.TryQueueSpin(new WheelChanges([new() { Text = "Z" }], SpinSeconds: 0.5), "", out var badChange);
        Check("wheel: a bad change refuses the spin and changes nothing", refused == null && badChange.Contains("spin time") && busy.FilledOptions.Count == 2 && busy.Waiting.Count == 2);

        busy.Land(first);
        busy.Finish(first);
        var secondRuns = busy.Current == second && second.IsRunning;
        busy.Finish(first); // an old timing ends nothing
        busy.Skip();
        var thirdRuns = busy.Current == changed;
        var last = busy.TryQueueSpin(null, "Last", out _, whenEnds: Note("Last"))!;
        var removed = busy.TryQueueSpin(null, "Removed", out _, whenEnds: Note("Removed"))!;
        busy.TryRemove(removed);
        busy.Clear();
        Check("wheel: finished, skipped, taken out and cleared spins each say how they ended, the next one starting each time", secondRuns && thirdRuns
            && outcomes.SequenceEqual([("First", RunOutcome.Finished), ("Second", RunOutcome.Skipped), ("Removed", RunOutcome.Removed), ("Last", RunOutcome.Removed), ("Changed", RunOutcome.Skipped)])
            && !busy.IsRunning && busy.Runs.Count == 0 && last.StartedAt == null);

        // paused: the running one's clock stops and nothing new starts (not after a skip either) until it's resumed
        var pausedRun = busy.TryQueueSpin(null, "Held", out _)!;
        var behind = busy.TryQueueSpin(null, "Behind", out _)!;
        busy.SetIsPaused(true);
        var frozen = pausedRun.Elapsed;
        System.Threading.Thread.Sleep(30);
        var stopped = pausedRun.IsPaused && pausedRun.Elapsed == frozen && busy.IsPaused;
        busy.Skip();
        var holds = busy.Current == null && busy.Waiting.SequenceEqual([behind]) && !behind.IsRunning;
        var queuedPaused = busy.TryQueueSpin(null, "Queued while paused", out _)!;
        holds &= busy.Current == null && busy.Waiting.Count == 2;
        busy.SetIsPaused(false);
        Check("wheel: paused, the running spin's clock stops and the next waits, even after a skip; resumed, the next starts",
            stopped && holds && busy.Current == behind && !behind.IsPaused && !busy.IsPaused && !queuedPaused.IsRunning);
        busy.Clear();
        Check("clip: pausing holds its queue only (Twitch's player plays on)", !new ClipWidget().PausesRuns && new AlertWidget().PausesRuns);

        busy.TryQueueSpin(null, "A", out _, whenEnds: Note("Off1"));
        busy.TryQueueSpin(null, "B", out _, whenEnds: Note("Off2"));
        busy.SetIsDisabled(true);
        Check("wheel: turned off, what it had ends and it takes nothing new (quietly)", busy.Runs.Count == 0 && outcomes[^2..].SequenceEqual([("Off2", RunOutcome.Removed), ("Off1", RunOutcome.Skipped)])
            && busy.TryQueueSpin(null, "", out var offError) == null && offError == "");
        busy.Dispose();

        wheel.TryRemoveOption("SQUATS");
        Check("wheel: remove by text (case ignored), unknown is an error", wheel.FilledOptions.Count == 1 && !wheel.TryRemoveOption("nope"));
        wheel.ClearOptions();
        Check("wheel: clear empties it", wheel.FilledOptions.Count == 0 && wheel.Options.Count == 1);

        // mic bounce: nothing up to Min, the top from Max, an upside-down parabola between; smoothing 0 jumps straight there
        Check("mic bounce: the curve rests below Min, rises fastest at Min, flattens into the top at Max", MicBounceWidget.Target(-45, -40, -10) == 0
            && Math.Abs(MicBounceWidget.Target(-25, -40, -10) - 0.75) < 1e-9 && MicBounceWidget.Target(0, -40, -10) == 1
            && MicBounceWidget.Target(-37, -40, -10) - MicBounceWidget.Target(-40, -40, -10) > MicBounceWidget.Target(-10, -40, -10) - MicBounceWidget.Target(-13, -40, -10));
        Check("mic bounce: smoothing 0 jumps there, more smoothing follows slower", MicBounceWidget.Smooth(0, 1, 20, 0) == 1
            && MicBounceWidget.Smooth(0, 1, 20, 50) > MicBounceWidget.Smooth(0, 1, 20, 200) && MicBounceWidget.Smooth(0, 1, 20, 50) < 1);
        var talker = new MicBounceWidget(); // Min -40 dB
        talker.Update(-20, 20);
        var talking = talker.IsTalking && talker.Level > 0;
        talker.Update(-60, 100);
        var held = talker.IsTalking;
        talker.Update(-60, 150);
        Check("mic bounce: talking while over Min, held through a short gap, then idle", talking && held && !talker.IsTalking);
        var range = new MicBounceWidget();
        Check("mic bounce: min has to be below max", !range.TrySetRange(-10, -20) && range.TrySetRange(-50, -5) && range.MinDb == -50 && range.MaxDb == -5);

        // a config with both kinds, saved and loaded the way widgets.json is
        var widgets = new WidgetsComponentModel();
        widgets.Configs.TryCreate("Default");
        var config = widgets.Config!;
        config.TryAddWidget(WidgetKind.Wheel, 0, out var saved);
        ((WheelWidget)saved).TryAddOption("Hydrate", 2, "#123456");
        config.TryAddWidget(WidgetKind.MicBounce, 1, out var bounce);
        ((MicBounceWidget)bounce).SetIdleImage("Images/me.png");
        ((MicBounceWidget)bounce).TrySetHeight(80);
        config.TryAddWidget(WidgetKind.Wheel, 2, out _);
        Check("widgets: new ones are named after their kind, numbered when taken", config.Widgets.Select(w => w.Name).SequenceEqual(["Wheel", "Mic Bounce", "Wheel 2"]));
        Check("widgets: names are unique (case ignored), blocks find them by name and kind", !config.TryRenameWidget(config.Widgets[2], "wheel")
            && config.TryRenameWidget(config.Widgets[2], "Big Wheel") && widgets.TryFindWidget("big wheel", WidgetKind.Wheel, out _, out _)
            && !widgets.TryFindWidget("Big Wheel", WidgetKind.MicBounce, out _, out var kindError) && kindError.Contains("isn't a mic bounce"));

        var reloaded = JsonSerializer.Deserialize<WidgetsComponentModel>(JsonSerializer.Serialize(widgets))!;
        var reloadedWheel = reloaded.Config!.Widgets[0] as WheelWidget;
        var reloadedBounce = reloaded.Config!.Widgets[1] as MicBounceWidget;
        Check("widgets: saved and loaded as the right kinds with their settings", reloadedWheel?.FilledOptions.Single() is { Text: "Hydrate", Weight: 2, Color: "#123456" }
            && reloadedBounce is { IdleImage: "Images/me.png", Height: 80, MinDb: -40, MaxDb: -10, Smoothing: 50 } && reloaded.Port == WidgetsComponentModel.DefaultPort);

        Check("widgets: a pasted one gets a free name", config.TryPasteWidget(config.Canvases[0], saved, 3) && config.Widgets[3].Name == "Wheel 2" && config.Widgets[3] != saved);

        // canvases: a config starts with one, widgets go in the middle of theirs, boxes are checked and saved, moving keeps it
        var main = config.Canvases.Single();
        Check("canvases: a new config has one, Main, 1920 x 1080; a new widget is centred on it", main is { Name: "Main", Width: 1920, Height: 1080 }
            && config.Widgets[0].Box is { Width: 700, Height: 700, X: 610, Y: 190 });
        var editorHidden = config.Widgets[0];
        editorHidden.SetIsHiddenInEditor(true);
        var hiddenJson = JsonSerializer.Serialize<WidgetModel>(editorHidden);
        Check("widgets: hidden in the editor is saved, and isn't hidden on stream", JsonSerializer.Deserialize<WidgetModel>(hiddenJson) is { IsHiddenInEditor: true, IsHidden: false });
        editorHidden.SetIsHiddenInEditor(false);
        var refusedNames = !config.TryAddCanvas("main", out _) && !config.TryAddCanvas("a/b", out _);
        var sideAdded = config.TryAddCanvas("Side", out var side);
        Check("canvases: names are unique (case ignored) and can't have / ? #; sizes are 100 to 7680", refusedNames && sideAdded && side is { Width: 1920, Height: 1080 } && !config.TrySetCanvasSize(side, 50, 1080)
            && config.TrySetCanvasSize(side, 1000, 500) && config.FindCanvas("SIDE") == side);
        var moving = config.Widgets[1];
        moving.TrySetBox(new WidgetBox(1800, 1000, 100, 100, 270));
        Check("boxes: a bad size is refused, a turn is kept within -180 to 180", !moving.TrySetBox(new WidgetBox(0, 0, 0, 100)) && moving.Box is { Rotation: -90, Width: 100 });
        Check("canvases: a widget moved to another keeps itself, and is brought back at least half onto it", config.TryMoveWidget(moving, side, 0) && config.CanvasOf(moving) == side
            && side.Widgets.Single() == moving && moving.Box is { X: 950, Y: 450 } && moving is MicBounceWidget { Height: 80 });

        config.TryAddWidget(side, WidgetKind.ImageParty, 0, out var partyWidget);
        var party = (ImagePartyWidget)partyWidget;
        var filled = party.Box.FillsCanvas && side.RectOf(party) == new WidgetBox(0, 0, 1000, 500) && party.AreaWidth == 1000;
        config.TrySetCanvasSize(side, 1200, 600);
        var followed = party.AreaWidth == 1200 && party.AreaHeight == 600;
        party.TrySetBox(new WidgetBox(10, 10, 300, 200));
        Check("image party: it bounces in its box, its canvas while it fills it", filled && followed && party.AreaWidth == 300 && party.AreaHeight == 200);

        config.TryAddWidget(side, WidgetKind.Meter, 0, out var gauge);
        config.TryRenameWidget(gauge, "Chudometer");
        var alarmBox = gauge.BoxOf(MeterWidget.AlarmRegion);
        Check("meter: one widget with two regions, the alarm's filling the canvas to start with, the meter's centred", gauge.RegionCount == 2
            && gauge.RegionIndex("alarm") == 1 && alarmBox.FillsCanvas && side.RectOf(gauge, 1) == new WidgetBox(0, 0, 1200, 600) && gauge.Box is { Width: 200, X: 500 });
        var regionPlaced = gauge.TrySetBox(1, new WidgetBox(10, 20, 300, 400)) && !gauge.TrySetBox(2, new WidgetBox(0, 0, 10, 10));
        config.TryMoveWidget(gauge, side, 0);
        Check("meter: a region is placed on its own (a region it hasn't is refused), and kept on the canvas when moved", regionPlaced
            && gauge.BoxOf(1) == new WidgetBox(10, 20, 300, 400) && gauge.Box.Width == 200);

        var layout = JsonSerializer.Deserialize<WidgetsComponentModel>(JsonSerializer.Serialize(widgets))!;
        Check("canvases: saved and loaded with their size, widgets and boxes (each region's)", layout.Config!.Canvases.Select(c => (c.Name, c.Width, c.Widgets.Count)).SequenceEqual([("Main", 1920, 3), ("Side", 1200, 3)])
            && layout.Config.FindWidget("Chudometer")!.BoxOf(1) == gauge.BoxOf(1) && layout.Config.FindWidget("Chudometer")!.Box == gauge.Box
            && layout.Config.FindWidget("Mic Bounce")!.Box == moving.Box && ((ImagePartyWidget)layout.Config.FindWidget("Bouncing Images")!).AreaWidth == 300);
        layout.Dispose();

        side.SetIsDisabled(true);
        var offWhileCanvasOff = party.IsDisabled && !party.IsOwnDisabled && !party.TryAddItem("x.png") && gauge.IsDisabled;
        var offLoaded = JsonSerializer.Deserialize<WidgetsComponentModel>(JsonSerializer.Serialize(widgets))!;
        var loadedOff = offLoaded.Config!.FindCanvas("Side")!.IsDisabled && offLoaded.Config.FindWidget("Chudometer")!.IsDisabled
            && !offLoaded.Config.FindWidget("Chudometer")!.IsOwnDisabled && offLoaded.Config.FindWidget("Mic Bounce")!.IsDisabled;
        offLoaded.Dispose();
        party.SetIsDisabled(true);
        side.SetIsDisabled(false);
        var ownKept = party.IsDisabled && !gauge.IsDisabled;
        party.SetIsDisabled(false);
        Check("canvases: one that's off has every widget on it off (its own on / off kept for when it's back), saved", offWhileCanvasOff && loadedOff && ownKept
            && !party.IsDisabled && config.Canvases[0].Widgets.All(w => !w.IsDisabled));
        Check("canvases: removing one removes its widgets", config.TryRemoveCanvas(side) && config.FindWidget("Chudometer") == null && config.Canvases.Count == 1);
        widgets.Dispose();
        reloaded.Dispose();
    }



    // ---- plinko: the board's shape, drops, the physics, saving ----
    private static void PlinkoModels()
    {
        var plinko = new PlinkoWidget();
        plinko.TryAddBucket("Big", 2);
        plinko.TryAddBucket("Small");
        plinko.TryAddBucket("Mid");
        var board = plinko.Board;
        double Width(PlinkoBucket b) => b.Right - b.Left;
        Check("plinko: the bottom is split by weight across the walls, a divider between each two", board.Buckets.Count == 3
            && Math.Abs(Width(board.Buckets[0]) - 2 * Width(board.Buckets[1])) < 1e-9 && Math.Abs(board.Buckets[0].Left + PlinkoBoard.WallX(board.Rows - 1)) < 1e-9
            && Math.Abs(board.Buckets[2].Right - PlinkoBoard.WallX(board.Rows - 1)) < 1e-9 && board.Drawn.Count == 5 + 2);
        Check("plinko: a triangle of pins, row r has r + 3 and one on the wall at each end", board.Pins().Count() == Enumerable.Range(0, 12).Sum(r => r + 5)
            && board.Pins().Where(p => p.Y == 4).Max(p => p.X) == PlinkoBoard.WallX(4));

        var each = new List<(string Bucket, int Number)>();
        RunOutcome? doneOutcome = null;
        var drop = plinko.TryQueueDrop(30, null, "Test", out _, whenEnds: o => doneOutcome = o, whenEachLands: (bucket, number) => each.Add((bucket, number)));
        Check("plinko: a drop starts at once when nothing runs", drop != null && plinko.IsDropping && plinko.Dropping == drop);

        var inside = true;
        var firstSeen = new Dictionary<int, (double X, double Y)>(); // where each ball dropped in (a step later, so near it)
        for (var i = 0; i < 60 * 50 && plinko.IsDropping; i++)
        {
            plinko.Step(0.02);
            foreach (var ball in plinko.Frame().Balls)
            {
                firstSeen.TryAdd(ball.Id, (ball.X, ball.Y));
                inside &= Math.Abs(ball.X) <= PlinkoBoard.WallX(Math.Clamp(ball.Y, PlinkoBoard.LidY, board.Rows - 1)) + 0.05
                    && ball.Y >= PlinkoBoard.LidY && ball.Y <= board.Floor;
            }
        }
        var names = new[] { "Big", "Small", "Mid" };
        Check("plinko: every ball lands in a bucket and stays inside the board", !plinko.IsDropping && inside && each.All(e => names.Contains(e.Bucket)));
        Check("plinko: balls drop in at random spots in the drop-in area, both sides of it", firstSeen.Count == 30
            && firstSeen.Values.All(p => Math.Abs(p.X) <= PlinkoBoard.SpawnHalfWidth + 0.15 && Math.Abs(p.Y - PlinkoBoard.SpawnY) <= PlinkoBoard.SpawnHalfHeight + 0.15)
            && firstSeen.Values.Any(p => p.X < -0.3) && firstSeen.Values.Any(p => p.X > 0.3));
        // Most: the bucket most landed in, the first to get there on a tie
        string Most(IEnumerable<string> results)
        {
            var counts = new Dictionary<string, int>();
            var best = "";
            foreach (var r in results)
            {
                counts[r] = counts.GetValueOrDefault(r) + 1;
                if (best == "" || counts[r] > counts[best]) best = r;
            }
            return best;
        }
        var showing = plinko.Frame().Result;
        Check("plinko: the drop's result shows once its last ball lands, it's not done yet", each.Select(e => e.Number).Order().SequenceEqual(Enumerable.Range(1, 30))
            && doneOutcome == null && showing != null && showing.Text == Most(each.Select(e => e.Bucket)) && plinko.LastResult == showing.Text && plinko.Frame().Counts.Sum() == 30);

        for (var i = 0; i < 60 * 50 && plinko.IsBusy; i++) plinko.Step(0.02);
        Check("plinko: once the result has gone the drop is finished, with every bucket in landing order and the result", doneOutcome == RunOutcome.Finished
            && drop!.Buckets.SequenceEqual(each.Select(e => e.Bucket)) && plinko.LastResults.SequenceEqual(drop.Buckets) && drop.Result == plinko.LastResult);
        Check("plinko: the balls go with it", plinko.Frame().Balls.Count == 0 && plinko.Frame().Counts.Sum() == 0 && plinko.Frame().Result == null && !plinko.IsRunning);

        var adder = new PlinkoWidget();
        adder.TryAddBucket("Nothing");
        adder.SetMode(PlinkoMode.Sum);
        var notNumber = adder.TryQueueDrop(1, null, "", out var sumError) == null && sumError.Contains("'Nothing' isn't a number");
        adder.TryRemoveBucket("Nothing");
        adder.TryAddBucket("10");
        adder.TryAddBucket("2.5");
        adder.TrySetDropTempo(0);
        var summed = adder.TryQueueDrop(6, null, "", out _)!;
        for (var i = 0; i < 60 * 50 && adder.IsBusy; i++) adder.Step(0.02);
        var expected = adder.LastResults.Sum(r => double.Parse(r, System.Globalization.CultureInfo.InvariantCulture));
        Check("plinko: Sum adds the buckets up (each a number, or the drop is refused)", notNumber && adder.LastResults.Count == 6
            && summed.Result == expected.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture));
        adder.Dispose();

        plinko.TrySetDropTempo(1);
        var slow = plinko.TryQueueDrop(3, null, "Slow", out _)!;
        for (var i = 0; i < 25; i++) plinko.Step(0.02);
        var oneIn = plinko.Frame().Balls.Count == 1;
        for (var i = 0; i < 40; i++) plinko.Step(0.02);
        Check("plinko: balls drop in one per drop tempo", oneIn && plinko.Frame().Balls.Count == 2);
        var waiting = plinko.TryQueueDrop(1, new PlinkoChanges(Buckets: [new() { Text = "Only" }], DropTempo: 0), "Next", out _)!;
        Check("plinko: a drop queued while one runs waits, its changes become the board's but not the running drop's",
            plinko.Waiting.SequenceEqual([waiting]) && plinko.Buckets.Single().Text == "Only" && plinko.Board.Buckets.Count == 3 && plinko.DropTempo == 0);
        for (var i = 0; i < 60 * 50 && plinko.Dropping == slow; i++) plinko.Step(0.02);
        var nextOnItsBoard = plinko.Dropping == waiting && plinko.Board.Buckets.Single().Text == "Only";
        for (var i = 0; i < 60 * 50 && plinko.IsBusy; i++) plinko.Step(0.02);
        Check("plinko: then it drops on its own board", nextOnItsBoard && waiting.Buckets.SequenceEqual(["Only"]));
        plinko.ClearBuckets();
        foreach (var name in names) plinko.TryAddBucket(name);
        plinko.TrySetDropTempo(1);

        plinko.TrySetMaxBalls(5);
        var overMax = plinko.TryQueueDrop(6, null, "", out var maxError) == null && maxError != "";
        var badCount = plinko.TryQueueDrop(0, null, "", out var countError) == null && countError != "";
        var empty = new PlinkoWidget();
        var noBuckets = empty.TryQueueDrop(1, null, "", out var bucketError) == null && bucketError != "";
        plinko.SetIsDisabled(true);
        var off = plinko.TryQueueDrop(1, null, "", out var offError) == null && offError == "";
        plinko.SetIsDisabled(false);
        Check("plinko: over max balls, 0 balls or no buckets is an error; off, quietly nothing", overMax && badCount && noBuckets && off);

        var skipped = plinko.TryQueueDrop(3, null, "", out _)!;
        for (var i = 0; i < 60; i++) plinko.Step(0.02);
        RunOutcome? skipOutcome = null;
        var skipWatch = plinko.TryQueueDrop(1, null, "", out _, whenEnds: o => skipOutcome = o)!;
        plinko.Skip();
        var skipClears = plinko.Dropping == skipWatch && plinko.Frame().Balls.Count == 0 && skipped.StartedAt != null;
        plinko.Clear();
        Check("plinko: a skipped drop's balls go, the next drop starts", skipClears && skipOutcome == RunOutcome.Skipped && !plinko.IsRunning);

        var ghost = new PlinkoWidget();
        ghost.TryAddBucket("A");
        ghost.TryAddBucket("B");
        ghost.SetBallsCollide(false);
        ghost.TrySetDropTempo(0);
        var landedCount = 0;
        ghost.TryQueueDrop(15, null, "", out _, whenEachLands: (_, _) => landedCount++);
        for (var i = 0; i < 60 * 50 && ghost.IsDropping; i++) ghost.Step(0.02);
        Check("plinko: balls that don't collide all land too", landedCount == 15);

        var delayed = new PlinkoWidget();
        delayed.TryAddBucket("Old");
        delayed.TrySetStartSeconds(0.5);
        var delayedRun = delayed.TryQueueDrop(1, new PlinkoChanges(Buckets: [new() { Text = "Ann" }, new() { Text = "Bob" }]), "", out _)!;
        for (var i = 0; i < 20; i++) delayed.Step(0.02);
        var waitsShowingNew = delayed.Frame().Balls.Count == 0 && delayed.Board.Buckets.Select(b => b.Text).SequenceEqual(["Ann", "Bob"])
            && delayedRun.StartDelay == 0.5 && delayedRun.Elapsed < TimeSpan.Zero;
        for (var i = 0; i < 10; i++) delayed.Step(0.02);
        Check("plinko: a drop shows its buckets for its start delay before its first ball", waitsShowingNew && delayed.Frame().Balls.Count == 1);
        delayed.Dispose();

        var wheelDelay = new WheelWidget();
        var setDelays = wheelDelay.TrySetStartSeconds(2) && !wheelDelay.TrySetStartSeconds(61) && wheelDelay.StartSeconds == 2;
        var reloadedDelay = (QueueWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(wheelDelay))!;
        Check("queues: every kind has a start delay (0 to 60 s, saved)", setDelays && reloadedDelay.StartSeconds == 2);

        plinko.TrySetRows(8);
        var reloaded = (PlinkoWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(plinko))!;
        Check("plinko: saved and loaded, its board built from them", reloaded.Rows == 8 && reloaded.MaxBalls == 5 && reloaded.DropTempo == 1
            && reloaded.Buckets.Select(b => b.Text).SequenceEqual(names) && reloaded.Board.Buckets.Count == 3 && reloaded.Board.Rows == 8);

        plinko.BucketList.TryMove(plinko.Buckets[2], 0);
        Check("plinko: buckets reorder", plinko.Buckets.Select(b => b.Text).SequenceEqual(["Mid", "Big", "Small"]) && plinko.Board.Buckets[0].Text == "Mid");

        foreach (var widget in new WidgetModel[] { plinko, empty, ghost, reloaded }) widget.Dispose();
    }



    // ---- dice: every shape a real solid numbered 1 to N, landing face up, the throw staying on the board, a queue, saving ----
    private static void DiceModels()
    {
        bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;
        bool NearV(V3 a, V3 b) => (a - b).Length < 1e-6;

        var badShapes = new List<int>();
        foreach (var sides in new[] { 2, 3, 4, 5, 6, 7, 8, 10, 12, 13, 14, 16, 20, 24, 25, 30, 60, 100, 1000 })
        {
            var shape = DieShape.For(sides);
            var numbered = shape.Faces.Where(f => f.Label > 0).Select(f => f.Label).Order().ToList();
            var ok = numbered.SequenceEqual(Enumerable.Range(1, sides))
                && Near(shape.Vertices.Max(v => v.Length), sides == 2 ? 0.5 : 1) && Near(shape.Size, sides == 2 ? 0.5 : 1)
                && shape.Faces.All(f => f.Corners.Length >= 3 && f.Center.Dot(f.Normal) > 0 && Near(f.Normal.Length, 1) && Near(f.Up.Length, 1)
                    && Math.Abs(f.Up.Dot(f.Normal)) < 1e-6 && f.Size > 0
                    && f.Corners.All(c => Math.Abs((shape.Vertices[c] - f.Center).Dot(f.Normal)) < 1e-6)  // flat
                    && shape.Vertices.All(v => (v - f.Center).Dot(f.Normal) < 1e-6));                    // nothing sticks out past it: convex
            if (!ok) badShapes.Add(sides);
        }
        Check($"dice: every shape is a convex solid with its faces numbered 1 to N once each (bad: {string.Join(", ", badShapes)})", badShapes.Count == 0);

        var six = DieShape.For(6);
        Check("dice: a d6 is a cube (8 corners, square faces), opposite faces add up to 7", six.Vertices.Count == 8 && six.Faces.All(f => f.Corners.Length == 4)
            && six.Faces.All(f => f.Label + six.Faces.First(o => o.Normal.Dot(f.Normal) < -0.99).Label == 7));
        Check("dice: d4, d8, d12, d20 are the usual solids, a d10 is a kite trapezohedron", DieShape.For(4).Vertices.Count == 4 && DieShape.For(8).Vertices.Count == 6
            && DieShape.For(12).Vertices.Count == 20 && DieShape.For(20).Vertices.Count == 12 && DieShape.For(10).Faces.All(f => f.Corners.Length == 4));

        var resting = true;
        foreach (var sides in new[] { 2, 4, 6, 10, 20, 37, 100 })
        {
            var shape = DieShape.For(sides);
            foreach (var label in new[] { 1, sides / 2, sides })
            {
                var face = shape.FaceOf(Math.Max(1, label));
                var turn = DieShape.Resting(face, 0.3);
                var top = shape.Faces.MaxBy(f => turn.Apply(f.Normal).Z)!;
                resting &= NearV(turn.Apply(face.Normal), new V3(0, 0, 1)) && NearV(turn.Apply(face.Up), new V3(Math.Sin(0.3), -Math.Cos(0.3), 0))
                    && top == face && Near(turn.Apply(new V3(1, 0, 0)).Length, 1) && Near(turn.Apply(new V3(0, 1, 0)).Dot(turn.Apply(new V3(0, 0, 1))), 0);
            }
        }
        Check("dice: resting turns a face towards the viewer, its number upright (tilted), and it's the one on top", resting);

        var thrown = Enumerable.Range(0, 12).Select(i => (Sides: (double)new[] { 4, 6, 8, 10, 12, 20 }[i % 6], Color: "", NumberColor: "")).ToList();
        var motion = DiceMotion.Simulate(thrown, 3, 1280, 720, 120, new Random(7));
        var times = Enumerable.Range(0, 121).Select(k => k * 0.025).ToList();
        bool OnBoard((double X, double Y, double H) p) => p.X >= 0 && p.X <= 1280 && p.Y >= 0 && p.Y <= 720;
        bool StaysOn(int i) => times.SkipWhile(t => !(OnBoard(motion.PositionAt(i, t)) && motion.PositionAt(i, t) is { X: > 60 and < 1220, Y: > 60 and < 660 }))
            .All(t => OnBoard(motion.PositionAt(i, t)));
        Check("dice: thrown in from outside an edge, they bounce, stay on the board once on it, and stop (on the table, or a die)",
            Enumerable.Range(0, thrown.Count).All(i => !OnBoard(motion.PositionAt(i, 0)) && StaysOn(i) && motion.PositionAt(i, 2.95) == motion.PositionAt(i, 3)
                && motion.PositionAt(i, 3).H < 0.6)
            && Enumerable.Range(0, thrown.Count).Count(i => motion.PositionAt(i, 3).H < 0.01) >= thrown.Count / 2
            && Enumerable.Range(0, thrown.Count).Any(i => times.Any(t => motion.PositionAt(i, t).H > 0.2)));
        bool LandsOnResult(DieRoll d, Mat3 turn) => d.LabelOf(d.Shown) == d.Result && d.Shape.Faces.Count(f => d.LabelOf(f.Label) == d.Result) == 1
            && turn.Apply(d.Shape.FaceOf(d.Shown).Normal).Z is var z && (d.ShowBig ? z < -0.97 : z > 0.97);
        Check("dice: each lands flat on the face showing its number (a d4 on it, its number big), hits sorted inside the roll",
            motion.Dice.Select((d, i) => d.Result >= 1 && d.Result <= thrown[i].Sides && LandsOnResult(d, motion.OrientationAt(i, 3)) && d.ShowBig == (d.Shape.Sides == 4)).All(b => b)
            && motion.Hits.Count > 0 && motion.Hits.SequenceEqual(motion.Hits.Order()) && motion.Hits.All(h => h >= TimeSpan.Zero && h <= TimeSpan.FromSeconds(3))
            && motion.Total == motion.Dice.Sum(d => d.Result));
        var edges = new HashSet<string>();
        var throws = new Random(5);
        for (var i = 0; i < 40; i++)
        {
            var start = DiceMotion.Simulate([(6, "", "")], 1, 1280, 720, 120, throws).PositionAt(0, 0);
            edges.Add(start.X < 0 ? "left" : start.X > 1280 ? "right" : start.Y < 0 ? "top" : "bottom");
        }
        Check("dice: thrown from every edge", edges.Count == 4);
        var seen = new HashSet<int>();
        var random = new Random(3);
        for (var i = 0; i < 300; i++) seen.Add((int)DiceMotion.Simulate([(6, "", "")], 0.5, 400, 400, 80, random).Dice[0].Result);
        Check("dice: every face comes up", seen.SetEquals(Enumerable.Range(1, 6)));

        var strips = DiceMotion.Simulate([.. Enumerable.Range(0, 4).Select(_ => (1, "", ""))], 3, 1280, 720, 120, new Random(11));
        var strip = DieShape.For(1);
        Check("dice: a d1 is a thick Möbius strip (a mesh, a 1 on each wide side where it lies flat): it lands on the board as a 1",
            strip.IsMesh && strip.Faces.Count == 64 * 4 && strip.Faces.Count(f => f.Label == 1) == 2 && strips.Total == 4
            && strip.Faces.Where(f => f.Label == 1).All(f => Math.Abs(f.Normal.Z) > 0.97)
            && strips.Dice.Select((d, i) => d.Result == 1 && d.LabelOf(d.Shown) == 1 && OnBoard(strips.PositionAt(i, 3))
                && strips.PositionAt(i, 2.95) is var before && strips.PositionAt(i, 3) is var after
                && Math.Abs(before.X - after.X) + Math.Abs(before.Y - after.Y) < 0.5).All(b => b));
        var big = Enumerable.Range(0, 3).Select(k => DiceMotion.Simulate([.. Enumerable.Range(0, 100).Select(i => ((double)new[] { 6, 20, 4, -6, 0, 12 }[i % 6], "", ""))],
            3, 1280, 720, 120, new Random(300 + k))).ToList();
        Check("dice: a hundred dice all end up on the board (the back rows are steered in, none get out)",
            big.All(m => Enumerable.Range(0, 100).All(i => OnBoard(m.PositionAt(i, 3)))));

        var zeros = DiceMotion.Simulate([.. Enumerable.Range(0, 4).Select(_ => (0.0, "", ""))], 3, 1280, 720, 120, new Random(12));
        Check("dice: a d0 is just a 0 on a puck: it stays flat the whole roll (only spinning), always rolls 0, lands on the board",
            DieShape.For(0).Glyph == "0" && zeros.Total == 0
            && zeros.Dice.Select((d, i) => d.Result == 0 && OnBoard(zeros.PositionAt(i, 3))
                && times.All(t => zeros.OrientationAt(i, t).Apply(new V3(0, 0, 1)).Z > 0.999)).All(b => b)
            && Enumerable.Range(0, 4).Any(i => !NearV(zeros.OrientationAt(i, 0).Apply(new V3(1, 0, 0)), zeros.OrientationAt(i, 3).Apply(new V3(1, 0, 0)))));

        // between d0 and d1: 0 to its sides, as much of the strip as it rolled, cut (a part one) from what it has
        var partStrips = Enumerable.Range(0, 20).Select(k => DiceMotion.Simulate([(0.75, "", ""), (-0.5, "", "")], 2, 800, 600, 100, new Random(900 + k), [2, 1])).ToList();
        Check("dice: one between d0 and d1 rolls 0 to its sides (either way), is that much of the strip, shows its number big, lands on the board",
            partStrips.All(m => m.Dice[0].Result is >= 0 and <= 0.75 && m.Dice[1].Result is <= 0 and >= -0.5
                && m.Dice.All(d => d.Shape.IsMesh && d.IsBig && d.Shape.Key == DieShape.Strip(Math.Abs(d.Faces.Result)).Key)
                && Enumerable.Range(0, 2).All(i => OnBoard(m.PositionAt(i, 2))))
            && partStrips.Select(m => m.Dice[0].Result).Distinct().Count() > 5);
        Check("dice: a part strip is its share of the whole one's way round, as big as it (0: a sliver)",
            DieShape.Strip(0.5).Faces.Count == 32 * 4 + 2 && DieShape.Strip(0).Faces.Count == 2 * 4 + 2 && DieShape.Strip(0).Key == DieShape.Strip(0.01).Key
            && Math.Abs(DieShape.Strip(1).Size - DieShape.For(1).Size) < 0.1 && DieShape.Strip(0.25).Size < DieShape.Strip(0.5).Size);
        var stripHalves = Enumerable.Range(0, 10).Select(k => DiceMotion.Simulate([(0.75, "", "")], 2, 800, 600, 100, new Random(950 + k), [2], portions: [0.5]).Dice[0]).ToList();
        Check("dice: half of one is cut from the strip it rolled (some of it kept, some cut away), counting half its number",
            stripHalves.All(d => d.Cut is { } cut && cut.Apply(d.Shape).Faces.Count is > 0 and var kept && kept < d.Shape.Faces.Count
                && Math.Abs(d.Result - Math.Round(d.Faces.Result * 0.5, Die.MaxPlaces)) < 1e-9));

        var decimals = Enumerable.Range(0, 30).Select(k => DiceMotion.Simulate([(5.5, "", "")], 2, 800, 600, 100, new Random(100 + k), [1])).ToList();
        bool Balances(DiceMotion m, int places)
        {
            var d = m.Dice[0];
            var x = d.Result;
            if (Math.Round(x, places) != x || x < 1 || x > 5.5 || d.Faces.BigText != DiceNumbers.Format(x, places)) return false;
            var low = (int)Math.Floor(x + 1e-9);
            var up = m.OrientationAt(0, 2).Apply(d.Shape.FaceOf(d.Shown).Normal).Z;
            var says = d.Shape.Faces.Where(f => f.Label > 0).Select(f => d.LabelOf(f.Label)).ToList();
            return d.LabelOf(d.Shown) == low && says.Order().SequenceEqual(Enumerable.Range(1, 6)) // its faces still say 1 to 6
                && (x == low ? up > 0.97 : up < 0.99995); // tipped off its face, as far as it's past the lower number
        }
        Check("dice: a d5.5 rolls 1 to 5.5 in tenths on a d6 (its faces 1 to 6), balancing between two numbers, drawn big",
            decimals.All(m => Balances(m, 1)) && decimals.Any(m => m.Dice[0].Result != Math.Floor(m.Dice[0].Result)) && decimals.All(m => m.Dice[0].IsBig)
            && DieFaces.Resting(5.5, 1).TextOf(6) == "6");
        var hundredths = Enumerable.Range(0, 30).Select(k => DiceMotion.Simulate([(5.5, "", "")], 2, 800, 600, 100, new Random(200 + k), [2])).ToList();
        Check("dice: decimal places as written: 5.50 rolls in hundredths",
            hundredths.All(m => Balances(m, 2)) && hundredths.Any(m => Math.Round(m.Dice[0].Result, 1) != m.Dice[0].Result));

        var negative = DiceMotion.Simulate([(-6, "", ""), (6, "", "")], 2, 800, 600, 100, new Random(5));
        Check("dice: a d-6 rolls -1 to -6 and takes away from the total, drawn inverted",
            negative.Dice[0].Result is >= -6 and <= -1 && negative.Total == negative.Dice[0].Result + negative.Dice[1].Result
            && negative.Dice[0].Faces.IsNegative && DiceWidget.ColorFor(negative.Dice[0].Faces, "", "#C62828") == "#39D7D7"
            && DiceWidget.ColorFor(negative.Dice[1].Faces, "", "#C62828") == "#C62828");

        // complex dice: each part a polygon rolled on its own, landing on its number (tipped towards the next for a decimal)
        var complexRolls = Enumerable.Range(0, 20).Select(k => DiceMotion.Simulate([(6, "", ""), (5.5, "", ""), (6, "", ""), (2, "", ""), (-1, "", ""), (1.5, "", "")],
            2, 800, 600, 100, new Random(400 + k), [0, 1, 0, 0, 0, 1], [(4, 0), (-4.5, 1), (0, 0), (-1, 0), (-2, 0), (10, 0)])).ToList();
        bool PartLands(DicePart part, double sides, int places, double turn)
        {
            var number = Math.Abs(part.Result);
            var whole = (int)Math.Floor(number + 1e-9);
            if (Math.Sign(part.Result) != Math.Sign(sides) || number < 1 || number > Math.Abs(sides) || Math.Round(number, places) != number
                || Polygon.Down(turn - part.Lean, part.Shape) != part.Landed)
                return false;
            if (part.Shape.LandsAnyway) return number == 1 && part.Lean == 0 && part.Shape.Numbered.All(e => part.Number(e) == (sides < 0 ? "-1" : "1"));
            var numbered = part.Shape.Numbered;
            var next = numbered.FirstOrDefault(e => part.Labels[e] == whole + 1, -1);
            var over = next < 0 ? 0 : ((part.Shape.NormalAngle(next) - part.Shape.NormalAngle(part.Landed)) % Math.Tau + Math.Tau) % Math.Tau;
            return part.Labels[part.Landed] == whole && numbered.Select(e => part.Labels[e]).Order().SequenceEqual(Enumerable.Range(1, numbered.Count))
                && part.Labels.Where((_, e) => !numbered.Contains(e)).All(l => l == 0) && Near(part.Lean, -(number - whole) * over);
        }
        bool Lands(DiceMotion m, int die, double real, int realPlaces, double imaginary, int imaginaryPlaces) => m.Dice[die].Faces.Complex is { } c
            && PartLands(c.Real, real, realPlaces, m.TumbleAt(die, 2).Alpha) && PartLands(c.Imaginary, imaginary, imaginaryPlaces, m.TumbleAt(die, 2).Beta);
        Check("dice: a complex die's parts each land on their number (relabelled 1 up round it, a decimal one tipped towards the next), its tumble done by the end",
            complexRolls.All(m => m.Dice[0].Faces.Complex is { } a && m.Dice[1].Faces.Complex is { } b && m.Dice[2].Faces.Complex == null
                && Lands(m, 0, 6, 0, 4, 0) && Lands(m, 1, 5.5, 1, -4.5, 1) && Lands(m, 3, 2, 0, -1, 0) && Lands(m, 4, -1, 0, -2, 0) && Lands(m, 5, 1.5, 1, 10, 0)
                && m.TumbleAt(0, 2) is { Turn: 1, RealDown: true, ImaginaryDown: true } && m.TumbleAt(0, 0) is { Turn: 0, RealDown: false, ImaginaryDown: false }
                && m.Dice[0].Result == a.Real.Result && m.Dice[0].Imaginary == a.Imaginary.Result && m.Dice[0].IsBig && !m.Dice[0].Faces.IsNegative
                && m.Dice[0].Faces.BigText == DiceNumbers.Complex(a.Real.Result, a.Imaginary.Result, 0, 0)
                && Enumerable.Range(0, 6).All(i => m.PositionAt(i, 2) is { X: > 0 and < 800, Y: > 0 and < 600 })
                && m.ImaginaryTotal == Math.Round(m.Dice.Sum(d => d.Imaginary), 6) && m.TotalText == DiceNumbers.Complex(m.Total, m.ImaginaryTotal))
            && complexRolls.Any(m => m.Dice[1].Faces.Complex!.Imaginary.Lean != 0) && complexRolls.Any(m => m.TumbleAt(0, 0.5).Turn is > 0 and < 1)
            && complexRolls.Any(m => m.Dice[5].Result == 1.5 && Near(Math.Abs(m.Dice[5].Faces.Complex!.Real.Lean), Math.PI / 2))); // a d1.5 coin's 1.5: on its rim
        var (reals, imaginaries) = (new HashSet<double>(), new HashSet<double>());
        var complexRandom = new Random(9);
        for (var i = 0; i < 120; i++)
        {
            var one = DiceMotion.Simulate([(6, "", "")], 0.5, 400, 400, 80, complexRandom, [0], [(4, 0)]).Dice[0];
            reals.Add(one.Result);
            imaginaries.Add(one.Imaginary);
        }
        var coins = new HashSet<double>();
        for (var i = 0; i < 60; i++) coins.Add(DiceMotion.Simulate([(2, "", "")], 0.5, 400, 400, 80, complexRandom, [0], [(1, 0)]).Dice[0].Result);
        Check("dice: a d(6+4i) rolls every real number and every imaginary one, a d(2+1i)'s coin both sides", reals.SetEquals([1, 2, 3, 4, 5, 6]) && imaginaries.SetEquals([1, 2, 3, 4])
            && coins.SetEquals([1, 2]));
        var flats = Enumerable.Range(1, 10).All(sides => PolygonShape.For(sides) is var shape && Enumerable.Range(0, 6).All(k => Polygon.Roll(shape, new Random(sides * 10 + k)) is var (turns, landed)
            && turns.Length >= 2 && Polygon.Down(turns[^1], shape) == landed && Math.Abs(Math.IEEERemainder(turns[^1] + shape.NormalAngle(landed) + Math.PI / 2, Math.Tau)) < 1e-6
            && (shape.LandsAnyway || shape.Labels[landed] > 0)));
        Check("dice: a flat die (a circle, a coin, a polygon up to 10) rolls until it lies flat on an edge (a coin on a side, not its rim)", flats
            && PolygonShape.For(2) is { Edges: 4, Numbered.Count: 2 } && PolygonShape.For(1) is { LandsAnyway: true, Numbered.Count: 3 } && PolygonShape.For(6).Numbered.Count == 6);
        var restingFaces = ComplexFaces.Resting(6, 0, 4, 0);
        var (corners, realNumbers, imaginaryNumbers) = Duoprism.Project(restingFaces, new Tumble(Polygon.RestingTurn(restingFaces.Real), Polygon.RestingTurn(restingFaces.Imaginary), 1, false, false));
        Check("dice: a complex die is drawn as every pair of corners, a number at each face", corners.Length == 24 && realNumbers.Length == 6 && imaginaryNumbers.Length == 4
            && restingFaces.Real.Labels[restingFaces.Real.Landed] == 6 && restingFaces.Imaginary.Labels[restingFaces.Imaginary.Landed] == 4
            && Duoprism.Project(ComplexFaces.Resting(2, 0, -1, 0), new Tumble(0, 0, 1, false, false)).Corners.Length == 4 * 24 && ComplexFaces.Resting(2, 0, -1, 0).Text == "2 - 1i");

        var parsed = Die.Parse("4d6 5d20, d8+2d100");
        string ParseError(string text) { try { Die.Parse(text); return ""; } catch (StreamAssistException ex) { return ex.Message; } }
        Check("dice: notation parses (counts, sides, d alone is one), bad notation says why", parsed.Count == 12 && parsed.Count(d => d.Sides == 6) == 4
            && parsed.Count(d => d.Sides == 20) == 5 && parsed[9].Sides == 8 && parsed[11].Sides == 100
            && ParseError("2x6") != "" && ParseError("2d1001").Contains("sides") && ParseError("3d1") == "" && ParseError("d0") == ""
            && Die.Parse("1d-6")[0].Sides == -6 && Die.Parse("2d5.5").All(d => d.Sides == 5.5 && d.Places == 1) && ParseError("d0.5") == "" && ParseError("d.75") == "" && ParseError("d1.0").Contains("decimal")
            && ParseError("d0.75!") == "" && ParseError("d1!").Contains("explode")
            && Die.Parse("d20.0")[0] is { Sides: 20, Places: 1 } && Die.Parse("d20.05")[0] is { Places: 2 } && Die.Parse("d20")[0].Places == 0
            && ParseError("d5.1234567").Contains("places") && DiceWidget.Notation([new() { Sides = 20, Places = 1 }, new() { Sides = 20 }]) == "1d20.0 1d20" && ParseError("101d6").Contains("more than")
            && ParseError("") == "no dice given");
        var complexParsed = Die.Parse("2d(6+4i) d20+d(5.5-4.25i)");
        Check("dice: complex notation parses (each part's sign and places), bad ones say why", complexParsed.Count == 4 && complexParsed[0] is { Sides: 6, Imaginary: 4, IsComplex: true }
            && !complexParsed[2].IsComplex && complexParsed[3] is { Sides: 5.5, Places: 1, Imaginary: -4.25, ImaginaryPlaces: 2 } && Die.Parse("d(-6+4.0i)")[0] is { Sides: -6, ImaginaryPlaces: 1 }
            && ParseError("d(6+11i)").Contains("10 sides") && ParseError("d(0.5+4i)").Contains("at least 1") && ParseError("d(6+0i)").Contains("at least 1") && ParseError("d(6+4)").Contains("complex")
            && ParseError("11d(6+4i)").Contains("complex dice") && ParseError("10d(6+4i) 90d6") == "" && Die.Parse("d(2+1i) d(1.5-1i)")[1] is { Sides: 1.5, Places: 1, Imaginary: -1 }
            && Die.Parse("d(10-10i) d(-10+10i) d(-10-10i)").Select(d => (d.Sides, d.Imaginary)).SequenceEqual([(10.0, -10.0), (-10.0, 10.0), (-10.0, -10.0)])
            && DiceWidget.Notation([.. complexParsed.Select(d => new DieData { Sides = d.Sides, Places = d.Places, Imaginary = d.Imaginary, ImaginaryPlaces = d.ImaginaryPlaces })])
                == "2d(6+4i) 1d20 1d(5.5-4.25i)");

        // counts: parts, taken away, none
        DieData Data(Die d) => new() { Sides = d.Sides, Places = d.Places, Imaginary = d.Imaginary, ImaginaryPlaces = d.ImaginaryPlaces, Portion = d.Portion };
        var portions = Die.Parse("1.5d6 -2d-6 0d10 -d4 -0.25d8");
        Check("dice: a count can be a part (a whole die and a part one), negative (taken away) or 0 (none, kept in the notation)",
            portions.Select(d => (d.Sides, d.Portion)).SequenceEqual([(6.0, 1.0), (6.0, 0.5), (-6.0, -1.0), (-6.0, -1.0), (10.0, 0.0), (4.0, -1.0), (8.0, -0.25)])
            && DiceWidget.Notation([.. portions.Select(Data)]) == "1.5d6 -2d-6 0d10 -1d4 -0.25d8" && DiceWidget.Notation([.. Die.Parse("0.5d6 0.5d6").Select(Data)]) == "2(0.5d6)"
            && Die.Parse("1.5d(6+4i)")[1] is { Portion: 0.5, IsComplex: true } && ParseError("-1d(6+4i)") == "" && ParseError("100.5d6").Contains("more than") && ParseError("0d6 100d6") == ""
            && ParseError("HI") != "" && ParseError("1000d10").Contains("more than") && ParseError("1d10000").Contains("sides")
            && DiceWidget.DiceProblem([.. Die.Parse("0d10").Select(Data)]) == "" && DiceWidget.DiceProblem([new() { Sides = 6, Portion = 2 }]).Contains("portion"));

        string Again(string text) => DiceWidget.Notation([.. Die.Parse(text).Select(DieData.From)]);
        Check("dice: groups repeat what's in them, inside each other too, and are written back as groups",
            Die.Parse("5(0.5d6 0.5d10)").Select(d => (d.Sides, d.Portion)).SequenceEqual(Enumerable.Repeat(new[] { (6.0, 0.5), (10.0, 0.5) }, 5).SelectMany(d => d))
            && Again("5(0.5d6 0.5d10)") == "5(0.5d6 0.5d10)" && Again("2(0.5d6) d20") == "2(0.5d6) 1d20" && Again("3(2d6)") == "6d6" && Again("-2(0.5d6)") == "2(-0.5d6)"
            && Again("2(3(0.5d6) d8)") == "2(3(0.5d6) 1d8)" && Again("2(d(6+4i) d8)") == "2(1d(6+4i) 1d8)" && Die.Parse("(d6)+(d8)").Count == 2
            && ParseError("1.5(d6)").Contains("whole number") && ParseError("0(d6)").Contains("whole number") && ParseError("2()").Contains("no dice") && ParseError("2(d6") != ""
            && ParseError("100(100(100(0d6)))").Contains("more than") && ParseError("51(2d6)").Contains("more than") && ParseError("50(2d6)") == ""
            && ParseError(new string('(', 50) + "d6" + new string(')', 50)).Contains("deep"));
        Check("dice: adv and dis are the dice twice, with or without brackets, not for complex dice or inside each other",
            Die.Parse("adv(d20 d4)").Select(d => (d.Sides, d.Keep, d.Set)).SequenceEqual([(20.0, DiceKeep.Highest, 0), (4.0, DiceKeep.Highest, 0), (20.0, DiceKeep.Highest, 1), (4.0, DiceKeep.Highest, 1)])
            && Again("adv d20 2d6") == "adv(1d20) 2d6" && Again("DIS(d20)") == "dis(1d20)" && Again("3(adv(d20))") == "3(adv(1d20))" && Again("adv(2(0.5d6))") == "adv(2(0.5d6))"
            && Again("-adv(d20)") == "dis(-1d20)" && Again("adv d20 dis d20") == "adv(1d20) dis(1d20)"
            && ParseError("adv(dis(d20))").Contains("inside") && ParseError("adv(d(6+4i))").Contains("complex") && ParseError("d6 adv").Contains("after it") && ParseError("adv(51d6)").Contains("more than")
            && DiceWidget.DiceProblem([new() { Keep = DiceKeep.Highest }]).Contains("twice") && DiceWidget.DiceProblem([.. Die.Parse("2(adv(d20 d6))").Select(DieData.From)]) == "");
        var chosen = Enumerable.Range(0, 20).Select(k => DiceMotion.Simulate([(20, "", ""), (20, "", ""), (20, "", ""), (20, "", ""), (6, "", "")], 1, 800, 600, 80, new Random(700 + k),
            controls: [.. Die.Parse("adv(d20) dis(d20) d6").Select(DieData.From)])).ToList();
        Check("dice: advantage counts the higher, disadvantage the lower; the other is dropped and fades once they've landed", chosen.All(m => m.Dice.Count(d => d.Dropped) == 2 && !m.Dice[4].Dropped
            && m.Total == Math.Max(m.Dice[0].Result, m.Dice[1].Result) + Math.Min(m.Dice[2].Result, m.Dice[3].Result) + m.Dice[4].Result
            && Enumerable.Range(0, 5).All(i => m.AlphaAt(i, 1) == 1 && Near(m.AlphaAt(i, 2), m.Dice[i].Dropped ? DiceMotion.DroppedAlpha : 1))));
        Check("dice: plain numbers, d% and what dice do once landed parse and are written back",
            Again("d20+5") == "1d20 +5" && Again("d20 + 5") == "1d20 +5" && Again("2d6-1d4-1.5") == "2d6 -1d4 -1.5" && Again("d20 - 2") == "1d20 -2" && Again("5+d-6") == "+5 1d-6" && Again("2(d6+3)") == "2(1d6 +3)"
            && Again("-(d6+3)") == "-1d6 -3" && Again("adv d20+5") == "adv(1d20) +5" && Again("-adv d20") == "dis(-1d20)" && Again("d%") == "1d100"
            && Again("4d6kh3") == "4d6kh3" && Again("2d20K") == "2d20kh1" && Again("2d20kl 2d20kl") == "2(2d20kl1)" && Again("4d6dl1") == "4d6dl1" && Again("(d8 d10)kh1") == "(1d8 1d10)kh1" && Again("2((d8 d10)kh1)") == "2((1d8 1d10)kh1)"
            && Again("3d6!") == "3d6!" && Again("d6!>=5") == "1d6!>=5" && Again("2d6r1") == "2d6r1" && Again("2d6ro<=2") == "2d6ro<=2" && Again("5d10>=8") == "5d10>=8" && Again("5d10>=8!kh3r1") == "5d10r1>=8!kh3" && Again("5d6=6") == "5d6=6"
            && Again("adv(4d6kh3)") == "adv(4d6kh3)" && Again("-4d6kh3") == "-4d6kh3" && Again("1.5d6! 2d6!") == "1.5d6! 2d6!");
        var accepted = new[] { "5", "4 d6", "1 2 3", "d6kh3kl1", "d6x", "d6r", "d1!", "d0!", "d(6+4i)!", "(d6+3)kh1", "adv(d20)kh1", "(d6!)kh1", "d20+9999999", "d20+" + new string('9', 400), "HI+5" }.Where(t => ParseError(t) == "").ToList();
        Check($"dice: notation that isn't a roll is refused ({string.Join(", ", accepted)})", accepted.Count == 0);
        DiceMotion Rolled(string text, int seed)
        {
            var list = Die.Parse(text).Select(DieData.From).ToList();
            return DiceMotion.Simulate([.. list.Select(d => (d.Sides, "", ""))], 1, 800, 600, 80, new Random(seed), [.. list.Select(d => d.Places)], portions: [.. list.Select(d => d.Portion)], controls: list);
        }
        double Sum(IEnumerable<DieRoll> rolls) => Math.Round(rolls.Sum(d => d.Result), 6);
        var seeds = Enumerable.Range(0, 25).ToList();
        Check("dice: a plain number is added to the total, and isn't a die", seeds.Select(k => Rolled("d20+5", k)).All(m => m.Dice.Count == 1 && m.Total == m.Dice[0].Result + 5 && m.WantsTotal)
            && Rolled("2d6-3", 1) is var less && less.Total == Sum(less.Dice) - 3 && Rolled("adv(d6+2)", 1) is var plus && plus.Total == plus.Dice.Max(d => d.Result) + 2);
        Check("dice: kh, kl, dh and dl count the right ones", seeds.All(k => Rolled("4d6kh3", k) is var kh && kh.Total == Sum(kh.Dice.OrderByDescending(d => d.Result).Take(3)) && kh.Dice.Count(d => d.Dropped) == 1
            && Rolled("4d6kl1", k) is var kl && kl.Total == kl.Dice.Min(d => d.Result) && Rolled("4d6dh1", k) is var dh && dh.Total == Sum(dh.Dice.OrderBy(d => d.Result).Take(3))
            && Rolled("(d4 d20)dl1", k) is var dl && dl.Total == dl.Dice.Max(d => d.Result) && Rolled("-3d6kh1", k) is var away && away.Total == away.Dice.Min(d => d.Result)
            && Rolled("2d6kh1 2d6kh1", k) is var two && two.Dice.Count(d => d.Dropped) == 2 && two.Dice.Take(2).Count(d => d.Dropped) == 1));
        Check("dice: >=5 counts the dice that are, the rest fade", seeds.All(k => Rolled("6d6>=5", k) is var m && m.Total == m.Dice.Count(d => d.Result >= 5) && m.Dice.All(d => d.Dropped == d.Result < 5)));
        var booms = seeds.Select(k => Rolled("4d4!", k)).ToList();
        Check("dice: an exploding die throws another for each highest, once the rest have landed, all counted; the roll lasts until they have too",
            booms.Any(m => m.Dice.Count > 4) && booms.Any(m => m.Dice.Count == 4) && booms.All(m => m.Total == Sum(m.Dice) && Near(m.Seconds, m.Dice.Max(d => d.End)) && m.Hits.All(h => h.TotalSeconds <= m.Seconds + 1e-6)
                && m.Dice.Where(d => d.Start == 0).Count() == 4 && m.Dice.GroupBy(d => d.Start).OrderBy(g => g.Key).ToList() is var rounds
                && rounds.Zip(rounds.Skip(1)).All(r => r.Second.Count() == r.First.Count(d => d.Result == 4) && Near(r.Second.Key, r.First.First().End))
                && Enumerable.Range(0, m.Dice.Count).All(i => m.Dice[i].Start == 0 || (m.AlphaAt(i, m.Dice[i].Start - 0.01) == 0 && m.AlphaAt(i, m.Dice[i].End) == 1))));
        var again = seeds.Select(k => Rolled("4d4r1", k)).ToList();
        Check("dice: a rerolled die fades where it lies and another is thrown for it (ro: once)", again.Any(m => m.Dice.Count > 4) && again.All(m => m.Dice.Count(d => !d.Dropped) == 4
                && m.Dice.All(d => d.Dropped == (d.Result == 1) && (d.DroppedAt ?? d.End) == d.End) && m.Total == Sum(m.Dice.Where(d => d.Result != 1)))
            && seeds.All(k => Rolled("3d6ro<=6", k) is var once && once.Dice.Count == 6 && once.Dice.Count(d => d.Dropped) == 3)
            && Rolled("2d6r<=6", 1) is var endless && endless.Dice.Count == 2 * (Die.MaxExtraThrows + 1) && endless.Dice.Count(d => !d.Dropped) == 2 && Rolled("60d6!>=1", 1).Dice.Count == Die.MaxDice);

        var keptWidget = new DiceWidget();
        var keptCopy = keptWidget.TrySetDiceText("2(adv(0.5d6)) (d8 d10)kh1 +5") ? System.Text.Json.JsonSerializer.Deserialize<DiceWidget>(System.Text.Json.JsonSerializer.Serialize(keptWidget)) : null;
        Check("dice: advantage is saved with the dice", keptCopy?.DiceText == "2(adv(0.5d6)) (1d8 1d10)kh1 +5");

        // a half cube by hand: lying on its cut a face up shows whole; cut up, the face underneath counts; on an edge, half each
        var cube = DieShape.For(6);
        var (upFace, sideFace) = (cube.FaceOf(5), cube.Faces.First(f => Near(f.Normal.Dot(cube.FaceOf(5).Normal), 0)));
        var halfUp = DieCut.For(cube, upFace.Normal, 0.5)!;
        var flatTurn = DieShape.Resting(upFace, 0);
        var across = DieCut.For(cube, (upFace.Normal + sideFace.Normal).Normalized, 0.5)!;
        var edgeUp = DieBody.Seen(cube, across, DieShape.Resting(upFace with { Normal = (upFace.Normal + sideFace.Normal).Normalized, Up = upFace.Normal.Cross(sideFace.Normal) }, 0));
        Check("dice: a cut die counts its faces by how much of each shows from above (only its cut showing: the one underneath)",
            DieBody.Seen(cube, halfUp, flatTurn) is [{ Face.Label: 5, Weight: > 0.99 }]
            && DieBody.Seen(cube, halfUp, DieShape.Resting(cube.FaceOf(2), 0)) is [{ Face.Label: 5, Weight: 1 }]
            && edgeUp.Count == 2 && edgeUp.All(f => Near(f.Weight, 0.5)) && edgeUp.Select(f => f.Face.Label).Order().SequenceEqual(new[] { 5, sideFace.Label }.Order()));
        var halves = Enumerable.Range(0, 400).Select(k => DiceMotion.Simulate([(6, "", "")], 0.5, 800, 600, 100, new Random(k), portions: [0.5]).Dice[0]).ToList();
        Check($"dice: half a d6 averages half of 3.5 ({halves.Average(d => d.Result):0.00}), its faces as they're numbered", Math.Abs(halves.Average(d => d.Result) - 1.75) < 0.12
            && halves.All(d => d.Faces.Labels.Count == 0 && d.Result is >= 0.5 and <= 3));

        var none = DiceMotion.Simulate([(10, "", "")], 2, 800, 600, 100, new Random(3), portions: [0]);
        Check("dice: 0d rolls nothing (no dice, no hits) and totals 0, which shows", none.Dice.Count == 0 && none.Hits.Count == 0 && none.Total == 0 && none.WantsTotal && none.TotalText == "0");

        var parts = Enumerable.Range(0, 10).Select(k => DiceMotion.Simulate([(6, "", ""), (6, "", ""), (-6, "", "")], 2, 800, 600, 100, new Random(300 + k), portions: [1, 0.5, -1])).ToList();
        Check("dice: a part die counts its share and is drawn cut (its number big); a taken-away one counts minus its number, runs backward, fades in and never shows it big",
            parts.All(m => m.Dice.Count == 3 && m.Dice[1].Cut != null && m.Dice[1].IsBig && m.Dice[1].Result == m.Dice[1].Faces.Result * 0.5
                && m.Dice[2].IsReversed && m.Dice[2].Result == -m.Dice[2].Faces.Result && m.Dice[2].Result > 0 && m.Dice[0].Cut == null
                && m.AlphaAt(2, 0) == 0 && m.AlphaAt(2, 1) == 1 && m.AlphaAt(0, 0) == 1 && !m.Dice[2].IsBig
                && m.Total == Math.Round(m.Dice.Sum(d => d.Result), Die.MaxPlaces) && m.WantsTotal && m.Hits.All(h => h >= TimeSpan.Zero && h <= TimeSpan.FromSeconds(2))));

        var cutRandom = new Random(5);
        Check("dice: a part die is cut at any angle and lean, keeping its share of the die's volume", new[] { 2, 4, 6, 8, 12, 20 }.All(sides => new[] { 0.25, 0.5, -0.8 }.All(portion =>
            {
                var shape = DieShape.For(sides);
                var cut = DieCut.Random(shape, portion, cutRandom)!;
                return Math.Abs(cut.Volume(shape) / new DieCut(cut.Normal, -10).Volume(shape) - Math.Abs(portion)) < 0.001;
            }))
            && parts.Select(m => Math.Round(m.Dice[1].Cut!.Normal.X, 3)).Distinct().Count() > 5);

        // how far a die's corners are off the table once it's stopped, lowest first
        static List<double> Corners(SimulatedDie d) => [.. d.Shape.Vertices.Select(v => d.Turns[^1].ToMat3().Apply(v).Z + d.Positions[^1].Z).Order()];
        Check("dice: one between two numbers is really thrown to stand on an edge: two corners on the table, the rest off it, tipped as far as it's between them",
            new[] { 4, 6, 8, 12, 20 }.All(sides => new[] { 0.2, 0.5, 0.8 }.All(share =>
            {
                var stood = DicePhysics.Simulate([sides], 21, 12, new Random(sides), thrownAs: [DieBody.Balancing(DieShape.For(sides), share)]).Dice[0];
                var heights = Corners(stood);
                var tipped = Math.Acos(Math.Abs(stood.Turns[^1].ToMat3().Apply(stood.Face.Normal).Z));
                var between = Math.Acos(stood.Face.Normal.Dot(stood.Toward!.Normal)) * share;
                return Math.Abs(heights[0]) < 0.05 && Math.Abs(heights[1]) < 0.05 && heights[2] > 0.05 && Math.Abs(tipped - Math.Min(between, Math.PI - between)) < 0.06;
            })));
        Check("dice: a cut one is thrown as what's left of it: it lies flat on a face or its cut, its faces that show adding up to the whole",
            new[] { 4, 6, 20, 37 }.All(sides => new[] { 0.25, 0.5, 0.9 }.All(portion =>
            {
                var shape = DieShape.For(sides);
                var cut = DieCut.Random(shape, portion, cutRandom)!;
                var body = DieBody.Part(shape, cut, portion);
                var lying = DicePhysics.Simulate([sides], 21, 12, cutRandom, thrownAs: [body]).Dice[0];
                var turn = lying.Turns[^1].ToMat3();
                return body.Landings.Any(l => turn.Apply(l.Normal).Z < -0.97) && lying.Face == DieBody.Seen(shape, cut, turn)[0].Face && Near(DieBody.Seen(shape, cut, turn).Sum(f => f.Weight), 1) && lying.Face.Label > 0
                    && Math.Abs(body.Points.Min(p => turn.Apply(p + body.Centre).Z) + lying.Positions[^1].Z) < 0.05;
            })));

        var halfComplex = DiceMotion.Simulate([(6, "", "")], 2, 800, 600, 100, new Random(23), imaginary: [(4, 0)], portions: [0.5]);
        var halfWidget = new DiceWidget();
        var halfSet = halfWidget.TrySetDiceText("0.5d(6+4i)");
        Check("dice: a part complex die counts its share of both parts and keeps that much of its drawn width",
            halfComplex.Dice[0] is { IsBig: true } h && h.Result == h.Faces.Result * 0.5 && h.Imaginary == h.Faces.Imaginary * 0.5
            && halfSet && halfWidget.DiceText == "0.5d(6+4i)" && halfWidget.Frame().Dice[0] is { Share: 0.5, Tumble: not null });

        // a taken-away die starts where a thrown one would land: still at first, then speeding up
        var back = DiceMotion.Simulate([(6, "", "")], 2, 800, 600, 100, new Random(21), portions: [-1]);
        double Moved(double from, double to) { var (a, b) = (back.PositionAt(0, from), back.PositionAt(0, to)); return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y); }
        Check("dice: a taken-away die's throw runs backward (barely moving at first, fast at the end)", Moved(0, 0.2) < Moved(1.8, 2) && back.Dice[0].Faces.TextOf(1).StartsWith('-') == false);
        var negativeFaces = DiceMotion.Simulate([(-6, "", "")], 1, 800, 600, 100, new Random(22)).Dice[0].Faces;
        Check("dice: a negative die's faces say their sign", Enumerable.Range(1, 6).All(l => negativeFaces.TextOf(l).StartsWith('-')) && DiceNumbers.SizeFor("-6") < DiceNumbers.SizeFor("6"));

        var dice = new DiceWidget();
        Check("dice: a new one rolls two d6, shown as notation", dice.DiceText == "2d6" && dice.Frame().Dice.Count == 2 && dice.Frame().Dice.All(p => p.Result == 6));
        Check("dice: bad settings are refused, all or nothing", DiceWidget.Check(new DiceChanges(Dice: [new() { Sides = 1001 }])).Contains("sides")
            && DiceWidget.Check(new DiceChanges(Color: "red")) != "" && DiceWidget.Check(new DiceChanges(RollSeconds: 0.1)) != ""
            && dice.TryQueueRoll(new DiceChanges(Dice: [new() { Sides = 8 }], RollSeconds: 0.1), "Bad", out var badError) == null && badError != "" && dice.DiceText == "2d6");

        RunOutcome? ended = null;
        var run = dice.TryQueueRoll(new DiceChanges(Dice: [new() { Sides = 6 }, new() { Sides = 6, Color = "#00f" }, new() { Sides = 20 }], RollSeconds: 2, ShowSeconds: 1),
            "Test", out _, whenEnds: o => ended = o);
        Check("dice: a roll starts at once, its dice become the widget's, its numbers wait until it lands", run != null && dice.Rolling == run && run.Motion != null
            && dice.DiceText == "2d6 1d20" && dice.Dice[1].Color == "#0000FF" && run.Rolls.Count == 0 && run.Total == 0 && !dice.Frame().Landed);
        dice.Land(run!);
        var frame = dice.Frame();
        Check("dice: landed, its numbers and total are kept and drawn", run!.Rolls.Count == 3 && dice.LastResult.Rolls.SequenceEqual(run.Rolls) && dice.LastResult.Total == run.Total
            && run.Rolls[2] is >= 1 and <= 20 && frame.Landed && frame.Total == DiceNumbers.Format(run.Total) && run.ImaginaryRolls.Count == 0 && frame.Dice.Select(p => p.Result).Order().SequenceEqual(run.Rolls.Order()));
        dice.Finish(run);
        Check("dice: then it's finished", ended == RunOutcome.Finished && !dice.IsRunning && !dice.Frame().Landed);

        var complexWidget = new DiceWidget();
        var complexSet = complexWidget.TrySetDiceText("1d(6+4i) 1d6");
        var restingComplex = complexWidget.Frame().Dice[0];
        var complexRun = complexWidget.TryQueueRoll(null, "Complex", out _);
        complexWidget.Land(complexRun!);
        var complexCopy = JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(complexWidget)) as DiceWidget;
        Check("dice: a widget with a complex die: resting on its highest numbers, its roll's imaginary parts kept, saved and loaded",
            complexSet && complexWidget.DiceText == "1d(6+4i) 1d6" && restingComplex is { Tumble: not null, Result: 6, Faces.BigText: "6 + 4i" }
            && complexRun!.ImaginaryRolls.Count == 2 && complexRun.ImaginaryRolls[0] is >= 1 and <= 4 && complexRun.ImaginaryRolls[1] == 0
            && complexWidget.LastResult.ImaginaryRolls.SequenceEqual(complexRun.ImaginaryRolls) && complexWidget.Frame().Total == DiceNumbers.Complex(complexRun.Total, complexRun.ImaginaryTotal)
            && complexCopy is { DiceText: "1d(6+4i) 1d6" });

        dice.TryApply(new DiceChanges(DieSize: 80, Color: "#123456", BoardWidth: 800, ShowTotal: false, HitSound: "Sounds/hit.wav"));
        var copy = JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(dice)) as DiceWidget;
        var broken = JsonSerializer.Deserialize<WidgetModel>("""{"kind":"Dice","id":"x","name":"D","dice":[{"sides":2000}],"rollSeconds":99,"color":"blue"}""") as DiceWidget;
        Check("dice: saved and loaded with its settings and each die's colour; bad values load as the defaults", copy is { DiceText: "2d6 1d20", DieSize: 80, Color: "#123456",
            BoardWidth: 800, ShowTotal: false, HitSound: "Sounds/hit.wav" } && copy.Dice[1].Color == "#0000FF" && copy.Dice[0].Color == ""
            && broken is { DiceText: "2d6", RollSeconds: 3, Color: DiceWidget.DefaultColor });
    }



    // ---- clip: a queue (labels, skip, remove, clear), ended only by its own timing, its max length, saving ----
    private static void ClipModels()
    {
        var clip = new ClipWidget();
        var a = new ClipInfo("a", "https://clips.twitch.tv/a", "First", "KingSirBigHoss", 20);
        var b = new ClipInfo("b", "https://clips.twitch.tv/b", "Second", "Hoss", 45);
        var c = new ClipInfo("c", "https://clips.twitch.tv/c", "Third", "Other", 10);
        var done = new List<(string, RunOutcome)>();
        Action<RunOutcome> Note(string id) => o => done.Add((id, o));
        var first = clip.TryQueueClip(a, "", whenEnds: Note("a"))!;
        var second = clip.TryQueueClip(b, "Shoutout", whenEnds: Note("b"))!;
        var third = clip.TryQueueClip(c, "", whenEnds: Note("c"))!;
        Check("clip: clips asked for while one plays wait their turn, labelled with their channel unless given one", clip.Playing == first
            && clip.Waiting.Count == 2 && first.Label == "KingSirBigHoss" && second.Label == "Shoutout" && clip.LastClip == a);

        clip.Finish(first);
        clip.Finish(first);
        Check("clip: when one ends the next plays; an old clip's timing doesn't end a newer one", clip.Playing == second && done.SequenceEqual([("a", RunOutcome.Finished)]));

        clip.Skip();
        Check("clip: skip ends this one and plays the next", clip.Playing == third && done[^1] == ("b", RunOutcome.Skipped));
        var waiting = clip.TryQueueClip(a, "", whenEnds: Note("a2"))!;
        clip.TryRemove(waiting);
        clip.TryQueueClip(b, "", whenEnds: Note("b2"));
        clip.Clear();
        Check("clip: a waiting one can be taken out, clear ends this one and drops the rest", !clip.IsPlaying && clip.Runs.Count == 0
            && done.Skip(2).SequenceEqual([("a2", RunOutcome.Removed), ("b2", RunOutcome.Removed), ("c", RunOutcome.Skipped)]) && clip.LastClip == c);
        Check("clip: Play Clip in its box needs a channel", !clip.TryRequestClip("  "));

        Check("clip: no max length takes any clip", clip.Allows(b));
        clip.TrySetMaxClipSeconds(30);
        Check("clip: a max length leaves longer clips out, a bad one is refused", clip.Allows(a) && !clip.Allows(b) && !clip.TrySetMaxClipSeconds(0) && clip.MaxClipSeconds == 30);
        Check("clip: a request's changes are checked, then made its own (0: any length)", clip.CheckChanges(new(TopClips: 0)) != "" && clip.CheckChanges(new(MaxClipSeconds: 0)) == ""
            && Apply(clip, new(MaxClipSeconds: 0, TopClips: 5)) && clip.MaxClipSeconds == null && clip.TopClips == 5);
        static bool Apply(ClipWidget widget, ClipChanges changes) { widget.Apply(changes); return true; }
        clip.TrySetMaxClipSeconds(30);
        clip.TrySetTopClips(100);

        clip.SetIsDisabled(true);
        Check("clip: off, quietly nothing", clip.TryQueueClip(a, "") == null);
        clip.SetIsDisabled(false);

        var reloaded = (ClipWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(clip))!;
        clip.TrySetMaxClipSeconds(null);
        var noMax = (ClipWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(clip))!;
        Check("clip: its max length is saved (empty: any)", reloaded.MaxClipSeconds == 30 && !reloaded.IsPlaying && noMax.MaxClipSeconds == null);
        Check("clip: top starts at 100 (all Twitch gives), 1 to 100, saved", reloaded.TopClips == 100 && clip.TrySetTopClips(10) && !clip.TrySetTopClips(0)
            && !clip.TrySetTopClips(101) && ((ClipWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(clip))!).TopClips == 10);
        clip.Dispose();

        // a clip link's id, however it's written; anything else isn't one
        Check("clip: links give their clip's id", ClipPicker.ClipIdOf("https://clips.twitch.tv/FunnyClip-ab_12") == "FunnyClip-ab_12"
            && ClipPicker.ClipIdOf("clips.twitch.tv/FunnyClip?tt_medium=x") == "FunnyClip"
            && ClipPicker.ClipIdOf("https://clips.twitch.tv/embed?clip=FunnyClip&parent=x") == "FunnyClip"
            && ClipPicker.ClipIdOf("https://www.twitch.tv/someone/clip/FunnyClip?filter=clips") == "FunnyClip"
            && ClipPicker.ClipIdOf("m.twitch.tv/someone/clip/FunnyClip") == "FunnyClip");
        Check("clip: channels, videos and other sites aren't clip links", ClipPicker.ClipIdOf("someone") == null
            && ClipPicker.ClipIdOf("https://www.twitch.tv/someone") == null && ClipPicker.ClipIdOf("https://www.twitch.tv/videos/123") == null
            && ClipPicker.ClipIdOf("https://example.com/someone/clip/FunnyClip") == null);
    }



    // ---- alert: its settings, its fades (shortened to fit), a queue, saving, a .webm's length ----
    private static void AlertModels()
    {
        var alert = new AlertWidget();
        Check("alert: bad settings are refused, all or nothing", !alert.TryApply(new(Seconds: 0)) && !alert.TryApply(new(Text: "x", FadeInSeconds: -1))
            && !alert.TryApply(new(MediaWidth: 101)) && !alert.TryApply(new(TextColor: "pink")) && !alert.TryApply(new(Volume: 2)) && alert.Text == "");
        Check("alert: good ones are its own", alert.TryApply(new(Text: "Hello\nthere", Seconds: 4, FadeInSeconds: 1, FadeOutSeconds: 2, TextColor: "#f80"))
            && alert.Text == "Hello\nthere" && alert.Seconds == 4 && alert.TextColor == "#FF8800");

        RunOutcome? ended = null;
        var started = false;
        var run = alert.TryQueueAlert(new(File: "Videos/hype.mp4", FontSize: 60), "Follow", out _, () => started = true, o => ended = o)!;
        Check("alert: queued with its changes made the widget's own, it starts at once, showing a moment later", started && alert.Showing == run
            && run.File == "Videos/hype.mp4" && run.IsVideo && alert.File == "Videos/hype.mp4" && alert.FontSize == 60 && run.Length == 4
            && run.Text == "Hello\nthere" && run.Position < 0 && run.Position >= -AlertWidget.LeadSeconds);
        Check("alert: it fades in, holds, then fades out by its length", run.AlphaAt(-0.1) == 0 && Math.Abs(run.AlphaAt(0.5) - 0.5) < 1e-9
            && run.AlphaAt(1.5) == 1 && Math.Abs(run.AlphaAt(3) - 0.5) < 1e-9 && run.AlphaAt(4) == 0);
        alert.SetLength(run, 2);
        var (fadeIn, fadeOut) = run.Fades();
        Check("alert: stretched to a short video, its fades shrink together to fit", run.Length == 2 && Math.Abs(fadeIn - 2.0 / 3) < 1e-9 && Math.Abs(fadeOut - 4.0 / 3) < 1e-9);

        var next = alert.TryQueueAlert(new(Text: "Next"), "", out _)!;
        var bad = alert.TryQueueAlert(new(Text: "Bad", Seconds: -1), "", out var badError);
        alert.Finish(run);
        Check("alert: one queued while another shows waits (a bad one is refused), then shows when that's finished", bad == null && badError.Contains("time")
            && ended == RunOutcome.Finished && alert.Showing == next && next.Label == "Manual" && next.FontSize == 60);
        alert.Clear();

        var reloaded = (AlertWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(alert))!;
        Check("alert: its settings are saved, its queue isn't", reloaded.Text == "Next" && reloaded.File == "Videos/hype.mp4" && reloaded.Seconds == 4
            && reloaded.FadeOutSeconds == 2 && reloaded.TextColor == "#FF8800" && !reloaded.IsRunning);

        alert.SetIsDisabled(true);
        Check("alert: off, quietly nothing", alert.TryQueueAlert(null, "", out var offError) == null && offError == "");
        alert.Dispose();
        reloaded.Dispose();

        // a .webm's length, read from its own header (Windows can't always open them): EBML, then a Segment of unknown
        // size holding Info: TimecodeScale 1 ms, Duration 2500 (ms)
        var webm = new List<byte> { 0x1A, 0x45, 0xDF, 0xA3, 0x80 };
        webm.AddRange([0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);
        var duration = BitConverter.GetBytes(2500.0);
        Array.Reverse(duration);
        byte[] info = [0x2A, 0xD7, 0xB1, 0x83, 0x0F, 0x42, 0x40, 0x44, 0x89, 0x88, .. duration];
        webm.AddRange([0x15, 0x49, 0xA9, 0x66, (byte)(0x80 | info.Length), .. info]);
        var path = Path.Combine(Path.GetTempPath(), $"sa-test-{Guid.NewGuid():N}.webm");
        File.WriteAllBytes(path, [.. webm]);
        var length = AlertMedia.LengthOf(path);
        File.Delete(path);
        Check("alert: a .webm's length is read from its header", length is { } seconds && Math.Abs(seconds - 2.5) < 1e-9);
    }



    // ---- meter: its level stops at empty and full, isn't saved; fewer steps bring it down; the alarm sound ----
    private static void MeterModels()
    {
        var meter = (MeterWidget)WidgetModel.Create(WidgetKind.Meter, "Chudometer");
        var raised = meter.ChangeLevel(3) == 3 && meter.ChangeLevel(10) == 5 && meter.IsFull && meter.ChangeLevel(1) == 5;
        var lowered = meter.ChangeLevel(-2) == 3 && meter.ChangeLevel(-100) == 0 && !meter.IsFull && meter.ChangeLevel(int.MinValue) == 0;
        Check("meter: changed a step at a time, it stops at empty and full (no error going past)", raised && lowered && meter.Steps == 5);

        Check("meter: a level outside 0 to its steps is refused", meter.TrySetLevel(4) && !meter.TrySetLevel(6) && !meter.TrySetLevel(-1) && meter.Level == 4);
        Check("meter: fewer steps than its level bring it down to full", meter.TrySetSteps(3) && meter.Level == 3 && meter.IsFull
            && !meter.TrySetSteps(0) && !meter.TrySetSteps(MeterWidget.MaxSteps + 1));
        Check("meter: bad settings are refused, good ones are its own", !meter.TrySetColor("pink") && meter.TrySetColor("#0f0") && meter.Color == "#00FF00");

        var drawn = 0;
        var saved = 0;
        meter.SettingsChanged += () => drawn++;
        meter.Changed += () => saved++;
        meter.ChangeLevel(-1);
        Check("meter: a level change is drawn again but not saved", drawn == 1 && saved == 0);

        meter.SetTitle("  ");
        meter.SetTitleFont("Impact");
        var json = JsonSerializer.Serialize<WidgetModel>(meter);
        var loaded = JsonSerializer.Deserialize<WidgetModel>(json) as MeterWidget;
        Check("meter: saved and loaded with its settings and box, its level is this session's (empty again); an empty title shows its name",
            loaded is { Steps: 3, Color: "#00FF00", TitleFont: "Impact", Title: "", Level: 0 } && loaded.Box == meter.Box
            && !json.Contains("level") && meter.ShownTitle == "Chudometer");

        meter.SetAlertText(" CHUD ALERT ");
        var alarmJson = JsonSerializer.Serialize<WidgetModel>(meter);
        Check("meter: its alarm's bad settings are refused, good ones are saved with it", !meter.TrySetAlarmVolume(1.5) && meter.TrySetAlarmVolume(0.25)
            && meter.AlertText == "CHUD ALERT" && JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(meter)) is MeterWidget { AlertText: "CHUD ALERT", AlarmVolume: 0.25 }
            && alarmJson.Contains("regionBoxes"));

        // the built-in alarm: a horn for the first half of each second, then only its echo, looping
        using var alarm = MeterSounds.Alarm();
        var loop = new LoopSamples(alarm);
        var rate = loop.WaveFormat.SampleRate;
        var samples = new float[rate * 3];
        var read = loop.Read(samples, 0, samples.Length);
        double Loudest(int from, int to) => samples.Skip(from).Take(to - from).Max(Math.Abs);
        Check("meter: the built-in alarm blares for half a second, then only its echo is left, over and over",
            read == samples.Length && Loudest(rate / 10, rate * 4 / 10) > 0.5 && Loudest(rate * 8 / 10, rate * 95 / 100) < 0.25
            && Loudest(rate * 21 / 10, rate * 24 / 10) > 0.5 && Loudest(rate * 28 / 10, rate * 295 / 100) < 0.25);
    }



    // an image party's area is its box's size, which its config tells it (here without a config)
    private static void SetArea(WidgetModel widget, double width, double height) =>
        typeof(WidgetModel).GetMethod("SetArea", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(widget, [width, height]);



    // ---- image party: copies, bouncing inside the canvas at a steady speed, mirror bounces, corners, saving ----
    private static async Task ImagePartyModels()
    {
        var party = new ImagePartyWidget();
        party.TryAddItem("Images/a.png");
        party.TryAddItem("Images/a.png", size: 150);
        party.TryAddItem("Images/b.gif", null, 300, 50);
        Check("image party: the same file twice is two copies, each its own id", party.Items.Count == 3 && party.Items.Select(i => i.Id).Distinct().Count() == 3);
        Check("image party: no file or a bad size, speed or time is refused", !party.TryAddItem("  ") && !party.TryAddItem("x.png", size: 0) && !party.TryAddItem("x.png", null, 100, -1)
            && !party.TryAddItem("x.png", 0) && party.Items.Count == 3 && party.Items[2].Speed == 50 && party.Items[0].Speed == ImagePartyWidget.DefaultSpeed);

        party.SetItemAspect(party.Items[0].Id, 0.5);
        party.TrySetSizeMultiplier(2);
        var (w, h) = party.SizeOf(party.Items[0]);
        Check("image party: an item is its size times the multiplier wide, its shape tall", w == 400 && h == 200);
        party.TrySetSizeMultiplier(1);

        SetArea(party, 1000, 600);
        party.TrySetSpeedMultiplier(2.5);
        party.TrySetRandomness(0.6);
        var inside = true;
        var steady = true;
        for (var i = 0; i < 1000; i++)
        {
            party.Step(0.02);
            foreach (var item in party.Items)
            {
                var (iw, ih) = party.SizeOf(item);
                inside &= item.X >= -1e-9 && item.Y >= -1e-9 && item.X + iw <= 1000 + 1e-9 && item.Y + ih <= 600 + 1e-9;
                steady &= Math.Abs(item.DirX * item.DirX + item.DirY * item.DirY - 1) < 1e-9;
            }
        }
        Check("image party: everything stays inside the canvas at a steady speed, random bounces and all", inside && steady);

        // a short step that didn't bounce (its direction unchanged) covers its speed times the multiplier
        var mover = new ImagePartyWidget();
        mover.TryAddItem("x.png", null, 10, 100);
        SetArea(mover, WidgetBox.MaxSize, WidgetBox.MaxSize);
        mover.TrySetSpeedMultiplier(3);
        mover.Step(0.0001);
        var movedRight = false;
        for (var i = 0; i < 20 && !movedRight; i++)
        {
            var item = mover.Items[0];
            var (x0, y0, dx, dy) = (item.X, item.Y, item.DirX, item.DirY);
            mover.Step(0.1);
            if (item.DirX != dx || item.DirY != dy) continue;
            movedRight = Math.Abs(Math.Sqrt(Math.Pow(item.X - x0, 2) + Math.Pow(item.Y - y0, 2)) - 30) < 1e-6;
        }
        Check("image party: an item moves at its speed times the multiplier", movedRight);
        mover.Dispose();

        var mirror = new ImagePartyWidget();
        mirror.TryAddItem("x.png", size: 100);
        SetArea(mirror, 1000, 700);
        mirror.TrySetSpeedMultiplier(4);
        mirror.Step(0.001);
        var start = (Math.Abs(mirror.Items[0].DirX), Math.Abs(mirror.Items[0].DirY));
        for (var i = 0; i < 500; i++) mirror.Step(0.02);
        var now = (Math.Abs(mirror.Items[0].DirX), Math.Abs(mirror.Items[0].DirY));
        Check("image party: at randomness 0 a bounce is a mirror (the angle never changes)", Math.Abs(start.Item1 - now.Item1) < 1e-9 && Math.Abs(start.Item2 - now.Item2) < 1e-9);

        // on a wide canvas, random bounces still come off the sides about as often as off the top and bottom
        foreach (var randomness in new[] { 0.3, 1.0 })
        {
            var wide = new ImagePartyWidget();
            for (var i = 0; i < 20; i++) wide.TryAddItem("x.png", null, 100, 400);
            wide.TrySetRandomness(randomness);
            for (var i = 0; i < 30000; i++) wide.Step(0.02);
            double sides = wide.Items.Sum(i => i.SideBounces), tops = wide.Items.Sum(i => i.TopBottomBounces);
            var share = sides / (sides + tops);
            Log($"image party: randomness {randomness}: {share:P0} of {sides + tops} bounces off the sides");
            Check($"image party: at randomness {randomness} about half the bounces are off the sides on a wide canvas", share is > 0.42 and < 0.58);
            wide.Dispose();
        }

        // a square item as big as the canvas hits two walls every step: a corner
        var corner = new ImagePartyWidget();
        corner.TryAddItem("Images/dvd.png", size: 100);
        SetArea(corner, 100, 100);
        corner.TrySetSpeedMultiplier(3);
        var hits = corner.Step(0.02);
        Check("image party: hitting a corner is noticed", hits.Count == 1);

        var reloaded = (ImagePartyWidget)JsonSerializer.Deserialize<WidgetModel>(JsonSerializer.Serialize<WidgetModel>(corner))!;
        Check("image party: its settings are saved, its items aren't (they only live while the app runs)", reloaded.Items.Count == 0 && reloaded.SpeedMultiplier == 3);

        Check("image party: remove takes every copy, clear takes the rest, something not in it is an error", party.TryRemoveItems("images/A.png")
            && party.Items.Single().Path == "Images/b.gif" && !party.TryRemoveItems("nope.png") && (ClearAll(party) && party.Items.Count == 0));
        static bool ClearAll(ImagePartyWidget p) { p.ClearItems(); return true; }

        // each item for its own time: 40 for a minute and 12 for two, then only the 12, then none
        var timed = new ImagePartyWidget();
        timed.TryAddItems("x.png", Enumerable.Repeat<(double?, double?, double?)>((60, null, null), 40).ToList());
        timed.TryAddItems("y.png", Enumerable.Repeat<(double?, double?, double?)>((120, 150, 300), 12).ToList());
        timed.TryAddItem("z.png");
        for (var i = 0; i < 59 * 50; i++) timed.Step(0.02);
        var all = timed.Items.Count == 53 && timed.Items[0].SecondsLeft(timed.Time) is > 0.9 and < 1.1 && timed.Items[^1].SecondsLeft(timed.Time) == null;
        for (var i = 0; i < 2 * 50; i++) timed.Step(0.02);
        var later = timed.Items.Count == 13 && timed.Items.Take(12).All(item => item.Path == "y.png" && item.Size == 150);
        timed.SetIsDisabled(true);
        timed.Step(120);
        var frozen = timed.Items.Count == 13;
        timed.SetIsDisabled(false);
        for (var i = 0; i < 60 * 50; i++) timed.Step(0.02);
        Check("image party: each item stays its own time (its time frozen while off), one with none stays", all && later && frozen
            && timed.Items.Single().Path == "z.png" && !timed.TryAddItems("x.png", Enumerable.Repeat<(double?, double?, double?)>((null, null, null), ImagePartyWidget.MaxItems).ToList()));
        timed.SetIsDisabled(true);
        Check("image party: off, adding is quietly nothing", !timed.TryAddItem("x.png") && timed.Items.Count == 1);
        timed.Dispose();

        corner.SetIsDisabled(true);
        var before = corner.Items[0].X;
        Check("image party: off, nothing moves", corner.Step(1).Count == 0 && corner.Items[0].X == before);

        foreach (var widget in new WidgetModel[] { party, mirror, corner, reloaded }) widget.Dispose();
    }



    // ---- widget blocks: they find their widget by name, Spin Wheel's When Done gets {winner} ----
    private static async Task WidgetBlockChecks()
    {
        var old = StreamAssist.Shell.GlobalContext.WidgetsComponentModel;
        var widgets = new WidgetsComponentModel();
        widgets.Configs.TryCreate("Default");
        widgets.Config!.TryAddWidget(WidgetKind.Wheel, 0, out var found);
        var wheel = (WheelWidget)found;
        StreamAssist.Shell.GlobalContext.WidgetsComponentModel = widgets;
        var ctx = new TriggerContext(TriggerPhase.Once, default, new Dictionary<string, string> { ["user"] = "Bob" });

        T Named<T>(T block, string widget) where T : BlockModel { ((ValueSlot)block.Slots[0]).SetText(widget); return block; }

        var add = Named(new AddWheelOptionAction(), "Wheel");
        ((ValueSlot)add.Slots[1]).SetText("{user}'s pick");
        await add.SafeRunAsync(ctx);
        Check("widget blocks: Add Wheel Option fills in parameters", wheel.FilledOptions.Single().Text == "Bob's pick");
        Check("widget blocks: the Widget dropdown lists that kind's widgets", ((MenuSlot)add.Slots[0]).Options.SequenceEqual(["Wheel"]));

        var spin = Named(new SpinWheelBlock(), "wheel");
        ((BlockSlot)spin.Slots[1]).TrySetBlock(new FormatRecordBlock { Template = "{user} got {winner}" });
        FormatRecordBlock.Log.Clear();
        await spin.SafeRunAsync(ctx);
        var spinning = await Named(new WheelSpinningCondition(), "Wheel").EvaluateAsync(ctx);
        var spun = wheel.Spinning!;
        wheel.Land(spun);
        var notYet = FormatRecordBlock.Log.Count == 0;
        wheel.Finish(spun);
        Check("widget blocks: Spin Wheel spins it, When Done runs with {winner} after the winner has shown", spinning && notYet
            && FormatRecordBlock.Log.SequenceEqual(["Bob got Bob's pick"]) && await Named(new WheelWinnerBlock(), "Wheel").EvaluateAsync(ctx) == "Bob's pick");

        // plinko: Drop Plinko runs When Each Lands per ball and When Done once, with the run's parameters
        widgets.Config!.TryAddWidget(WidgetKind.Plinko, 1, out var foundPlinko);
        var plinko = (PlinkoWidget)foundPlinko;
        plinko.TryAddBucket("10");
        plinko.TryAddBucket("100");
        plinko.TrySetDropTempo(0);
        var drop = Named(new DropPlinkoBlock(), "Plinko");
        ((ValueSlot)drop.Slots[1]).SetText("3");
        ((BlockSlot)drop.Slots[2]).TrySetBlock(new FormatRecordBlock { Template = "{user} ball {ball} in {bucket}" });
        ((BlockSlot)drop.Slots[3]).TrySetBlock(new FormatRecordBlock { Template = "done: {result} of {results}" });
        FormatRecordBlock.Log.Clear();
        await drop.SafeRunAsync(ctx);
        var dropping = await Named(new PlinkoDroppingCondition(), "Plinko").EvaluateAsync(ctx);
        for (var i = 0; i < 60 * 50 && plinko.IsBusy; i++) plinko.Step(0.02);
        await Task.Delay(100); // the When blocks run on their own
        var landings = FormatRecordBlock.Log.Where(l => l.StartsWith("Bob ball")).ToList();
        var results = string.Join(", ", plinko.LastResults);
        var everyBucket = Named(new PlinkoResultsBlock(), "Plinko").Pick("Give", "Every Bucket");
        Check("widget blocks: Drop Plinko runs When Each Lands per ball with {ball} and {bucket}, then When Done with {result} and {results}", dropping
            && landings.Count == 3 && landings.All(l => l.EndsWith(" in 10") || l.EndsWith(" in 100")) && FormatRecordBlock.Log.Last() == $"done: {plinko.LastResult} of {results}"
            && await Named(new PlinkoResultsBlock(), "Plinko").EvaluateAsync(ctx) == plinko.LastResult && await everyBucket.EvaluateAsync(ctx) == results
            && !await Named(new PlinkoDroppingCondition(), "Plinko").EvaluateAsync(ctx));
        var none = Named(new DropPlinkoBlock(), "Plinko");
        ((ValueSlot)none.Slots[1]).SetText("0");
        Check("widget blocks: Drop Plinko with 0 balls fails the run", !await none.SafeRunAsync(ctx));

        // clip: Play Clip asks Twitch through the chatbot (none here: an error, also while one plays: it queues)
        widgets.Config!.TryAddWidget(WidgetKind.Clip, 2, out var foundClip);
        var clipWidget = (ClipWidget)foundClip;
        var oldChatbot = StreamAssist.Shell.GlobalContext.ChatbotManager;
        StreamAssist.Shell.GlobalContext.ChatbotManager = null;
        var play = Named(new PlayClipBlock(), "Clip");
        var noChatbot = !await play.SafeRunAsync(new TriggerContext(TriggerPhase.Once, default, new Dictionary<string, string> { ["target"] = "kingsirbighoss" }));
        clipWidget.TryQueueClip(new ClipInfo("x", "", "Playing", "Someone", 30), "");
        var playing = await Named(new ClipPlayingCondition(), "Clip").EvaluateAsync(ctx);
        var stillAsks = !await play.SafeRunAsync(new TriggerContext(TriggerPhase.Once, default, new Dictionary<string, string> { ["target"] = "kingsirbighoss" }));
        clipWidget.Clear();
        StreamAssist.Shell.GlobalContext.ChatbotManager = oldChatbot;
        Check("widget blocks: Play Clip needs the chatbot (an error), also while a clip plays (it'd queue)", noChatbot && playing && stillAsks
            && !await Named(new ClipPlayingCondition(), "Clip").EvaluateAsync(ctx));

        // image party: Add needs a file that's there, Remove and Clear take items off
        widgets.Config!.TryAddWidget(WidgetKind.ImageParty, 3, out var foundParty);
        var partyWidget = (ImagePartyWidget)foundParty;
        var addMissing = Named(new AddPartyItemAction(), "Bouncing Images");
        ((ValueSlot)addMissing.Slots[1]).SetText("Images/not-there.png");
        var addFailed = !await addMissing.SafeRunAsync(ctx);
        partyWidget.TryAddItem("Images/a.png");
        partyWidget.TryAddItem("Images/a.png");
        partyWidget.TryAddItem("Images/b.png");
        var remove = Named(new RemovePartyItemAction(), "Bouncing Images");
        ((ValueSlot)remove.Slots[1]).SetText("Images/a.png");
        var removed = await remove.SafeRunAsync(ctx) && partyWidget.Items.Single().Path == "Images/b.png";
        var cleared = await Named(new ClearPartyAction(), "Bouncing Images").SafeRunAsync(ctx) && partyWidget.Items.Count == 0;
        Check("widget blocks: Add Party Item needs a file that's there, Remove takes every copy, Clear takes the rest", addFailed && removed && cleared);

        var missing = Named(new ClearWheelAction(), "Nope");
        Check("widget blocks: an unknown widget fails the run", !await missing.SafeRunAsync(ctx));

        await Named(new ShowWidgetAction(), "Wheel").SafeRunAsync(ctx);
        var hidden = wheel.IsHidden && !wheel.IsDisabled;
        await add.SafeRunAsync(new TriggerContext(TriggerPhase.Once, default, new Dictionary<string, string> { ["user"] = "Al" }));
        var hiddenSpins = wheel.TryQueueSpin(null, "", out _) != null && wheel.IsSpinning;
        wheel.Clear();
        Check("widget blocks: Show Widget toggles hidden, a hidden widget still runs (takes changes, spins)", hidden && wheel.FilledOptions.Count == 2 && hiddenSpins);
        var reloadedHidden = JsonSerializer.Deserialize<WidgetsComponentModel>(JsonSerializer.Serialize(widgets))!;
        Check("widget blocks: hidden is saved", reloadedHidden.Config!.Widgets.OfType<WheelWidget>().Single().IsHidden);
        reloadedHidden.Dispose();
        await Named(new ShowWidgetAction(), "Wheel").SafeRunAsync(ctx);
        wheel.SetIsDisabled(true);
        Check("widget blocks: shown again; a widget that's off doesn't spin (quietly)", !wheel.IsHidden && wheel.TryQueueSpin(null, "", out var offError) == null && offError == "");

        StreamAssist.Shell.GlobalContext.WidgetsComponentModel = old;
        widgets.Dispose();

        // the block lists: Twitch's blocks in subgroups, its heading counting them all
        var palette = new BlockPaletteViewModel(null, BlockGroup.Twitch, BlockGroup.Widgets);
        var twitch = palette.Groups.Single(g => g.Group == BlockGroup.Twitch);
        Check("subgroups: a group's blocks split into subgroups, its count is all of them",
            twitch.Subgroups.Any(s => s.Title == "Moderation") && twitch.Count == twitch.Cards.Count + twitch.Subgroups.Sum(s => s.Cards.Count)
            && twitch.HeadingText == $"Twitch ({twitch.Count})" && palette.Groups.Single(g => g.Group == BlockGroup.Widgets).Subgroups.Select(s => s.Title).SequenceEqual(["Bouncing Images", "Clip", "Mic Bounce", "Plinko", "Wheel"]));
        palette.Dispose();
    }



    // ---- widgets from C#: queued runs are tasks that finish however they end, changes become the widget's, labels ----
    private static async Task WidgetApiChecks()
    {
        var old = StreamAssist.Shell.GlobalContext.WidgetsComponentModel;
        var widgets = new WidgetsComponentModel();
        widgets.Configs.TryCreate("Default");
        var config = widgets.Config!;
        config.TryAddWidget(WidgetKind.Wheel, 0, out var foundWheel);
        config.TryAddWidget(WidgetKind.Alert, 1, out var foundAlert);
        config.TryAddWidget(WidgetKind.Plinko, 2, out var foundPlinko);
        config.TryAddWidget(WidgetKind.ImageParty, 3, out var foundParty);
        config.TryAddWidget(WidgetKind.MicBounce, 4, out _);
        config.TryAddWidget(WidgetKind.Dice, 5, out var foundDice);
        var dice = (DiceWidget)foundDice;
        var (wheel, alert, plinko, party) = ((WheelWidget)foundWheel, (AlertWidget)foundAlert, (PlinkoWidget)foundPlinko, (ImagePartyWidget)foundParty);
        StreamAssist.Shell.GlobalContext.WidgetsComponentModel = widgets;
        var api = new WidgetsScriptApi(new TriggerContext(TriggerPhase.Once, default));

        var spin = api.SpinWheelAsync("Wheel", new WheelSpin { Label = "Redeem", Options = ["A", new Choice("B", 3, "#00FF00")], SpinSeconds = 2 });
        var queued = wheel.Spinning is { Label: "Redeem" } && wheel.FilledOptions.Select(o => o.Text).SequenceEqual(["A", "B"])
            && wheel.FilledOptions[1] is { Weight: 3, Color: "#00FF00" } && wheel.SpinSeconds == 2 && !spin.IsCompleted;
        var second = api.SpinWheelAsync("Wheel");
        var counts = api.IsRunning("Wheel") && api.CountQueued("Wheel") == 1 && wheel.Waiting[0].Label == "Script";
        wheel.Land(wheel.Spinning!);
        wheel.Finish(wheel.Spinning!);
        var result = await spin.WaitAsync(TimeSpan.FromSeconds(5));
        api.Skip("Wheel");
        var skipped = await second.WaitAsync(TimeSpan.FromSeconds(5));
        Check("widgets api: a spin is a task finished with its winner; its options and times become the wheel's, its label shows; a skipped one says so",
            queued && counts && result.Outcome == RunOutcome.Finished && result.Winner is "A" or "B" && api.GetWheelWinner("Wheel") == result.Winner
            && skipped is { Outcome: RunOutcome.Skipped, Winner: "" });

        var secret = api.SpinWheelAsync("Wheel", new WheelSpin { Options = [new Choice("Budder", Label: "?")], SpinSeconds = 1 });
        var shownSlice = wheel.Spinning?.Slices is [{ Text: "Budder", Shown: "?" }];
        var savedLabel = wheel.FilledOptions[0].Label == "?"
            && System.Text.Json.JsonSerializer.Serialize(new WidgetOptionList("o", "w", () => "W").GetData()).Contains("label") == false;
        var labelList = new WidgetOptionList("o", "w", () => "W");
        labelList.LoadData([new WidgetOptionData { Text = "Margarine", Label = " ? " }, new WidgetOptionData { Text = "Dirt" }]);
        var roundTrip = labelList.GetData() is [{ Text: "Margarine", Label: "?" }, { Text: "Dirt", Label: null }];
        wheel.Land(wheel.Spinning!);
        wheel.Finish(wheel.Spinning!);
        var secretResult = await secret.WaitAsync(TimeSpan.FromSeconds(5));
        Check("widgets api: an option's label is drawn instead of its text, the winner is still its text; saved only when set",
            shownSlice && savedLabel && roundTrip && secretResult.Winner == "Budder");
        wheel.ClearOptions();
        wheel.TryAddOption("A");
        wheel.TryAddOption("B", 3, "#00FF00");

        var badSpin = false;
        try { await api.SpinWheelAsync("Wheel", new WheelSpin { Options = [new Choice("C", 0)] }); }
        catch (StreamAssistException ex) { badSpin = ex.Message.Contains("weight"); }
        wheel.SetIsDisabled(true);
        var ignored = await api.SpinWheelAsync("Wheel");
        wheel.SetIsDisabled(false);
        Check("widgets api: a bad change is an error (nothing queued), a wheel that's off ignores it", badSpin && !wheel.IsRunning
            && ignored.Outcome == RunOutcome.Ignored && wheel.FilledOptions.Count == 2);

        var noFile = false;
        try { await api.ShowAlertAsync("Alert", new Alert { File = "Images/not-there.png" }); }
        catch (StreamAssistException ex) { noFile = ex.Message.Contains("no file"); }
        var shown = api.ShowAlertAsync("Alert", new Alert { Text = "Thanks for the follow!", FadeInSeconds = 0.2, Label = "Follow" });
        var waiting = api.ShowAlertAsync("Alert", new Alert { Text = "Next" });
        var alertQueued = alert.Showing is { Text: "Thanks for the follow!", FadeInSeconds: 0.2, Label: "Follow" } && api.CountQueued("Alert") == 1 && alert.Text == "Next";
        alert.Finish(alert.Showing!);
        api.ClearQueue("Alert");
        Check("widgets api: an alert needs its files to be there, then it's queued and finished; cleared, the one showing is skipped",
            noFile && alertQueued && await shown.WaitAsync(TimeSpan.FromSeconds(5)) == RunOutcome.Finished && await waiting.WaitAsync(TimeSpan.FromSeconds(5)) == RunOutcome.Skipped);

        var landings = new List<string>();
        var drop = api.DropPlinkoAsync("Plinko", new PlinkoDrop { Balls = 4, Buckets = ["10", "100"], DropTempo = 0, ResultSeconds = 0,
            WhenEachLands = (bucket, _) => { lock (landings) landings.Add(bucket); return Task.CompletedTask; } });
        for (var i = 0; i < 60 * 50 && plinko.IsBusy; i++) plinko.Step(0.02);
        var dropped = await drop.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(100); // When Each Lands runs on its own
        Check("widgets api: a drop is a task finished with every bucket and the result, When Each Lands gets each ball", dropped.Outcome == RunOutcome.Finished
            && dropped.Buckets.Count == 4 && dropped.Buckets.All(b => b is "10" or "100") && dropped.Result == plinko.LastResult && landings.Count == 4
            && plinko.Buckets.Select(b => b.Text).SequenceEqual(["10", "100"]));

        var rolled = api.RollDiceAsync("Dice", new DiceRoll { Dice = [.. Die.Parse("4d6"), new Die(20, "#3366FF")], RollSeconds = 1, Label = "!dice" });
        var rollQueued = dice.Rolling is { Label: "!dice" } && dice.DiceText == "4d6 1d20" && dice.Dice[4].Color == "#3366FF" && !rolled.IsCompleted;
        dice.Land(dice.Rolling!);
        dice.Finish(dice.Rolling!);
        var rollResult = await rolled.WaitAsync(TimeSpan.FromSeconds(5));
        var badRoll = false;
        try { await api.RollDiceAsync("Dice", new DiceRoll { Dice = [1001] }); }
        catch (StreamAssistException ex) { badRoll = ex.Message.Contains("sides"); }
        dice.SetIsDisabled(true);
        var ignoredRoll = await api.RollDiceAsync("Dice");
        dice.SetIsDisabled(false);
        Check("widgets api: a roll is a task finished with each die's number and the total; bad dice are an error, a widget that's off ignores it",
            rollQueued && rollResult.Outcome == RunOutcome.Finished && rollResult.Rolls.Count == 5 && rollResult.Rolls.Take(4).All(n => n is >= 1 and <= 6)
            && rollResult.Total == rollResult.Rolls.Sum() && api.GetDiceResult("Dice").Total == rollResult.Total && badRoll
            && ignoredRoll is { Outcome: RunOutcome.Ignored, Rolls.Count: 0, Total: 0 } && rollResult.ImaginaryRolls.Count == 0 && rollResult.TotalText == rollResult.Total.ToString());
        var complexRolled = api.RollDiceAsync("Dice", new DiceRoll { Dice = [new Die(6, Imaginary: 4), 6], RollSeconds = 1 });
        dice.Land(dice.Rolling!);
        dice.Finish(dice.Rolling!);
        var complexResult = await complexRolled.WaitAsync(TimeSpan.FromSeconds(5));
        Check("widgets api: a roll with a complex die gives each die's imaginary part and the imaginary total",
            complexResult is { Outcome: RunOutcome.Finished, ImaginaryRolls.Count: 2 } && complexResult.ImaginaryRolls[0] is >= 1 and <= 4 && complexResult.ImaginaryRolls[1] == 0
            && complexResult.ImaginaryTotal == complexResult.ImaginaryRolls[0] && complexResult.TotalText == $"{complexResult.Total} + {complexResult.ImaginaryTotal}i"
            && api.GetDiceResult("Dice").ImaginaryTotal == complexResult.ImaginaryTotal && dice.DiceText == "1d(6+4i) 1d6");
        var tenthsRolled = api.RollDiceAsync("Dice", new DiceRoll { Dice = Die.Parse("10d1.9"), RollSeconds = 1 });
        dice.Land(dice.Rolling!);
        dice.Finish(dice.Rolling!);
        var tenths = await tenthsRolled.WaitAsync(TimeSpan.FromSeconds(5));
        Check("widgets api: a roll's total is each die's number (to its places) added up, with no adding error; the last result is the same",
            tenths.Rolls.All(n => Math.Round(n, 1) == n) && tenths.Total == Math.Round(tenths.Rolls.Sum(), 6) && Math.Round(tenths.Total, 1) == tenths.Total
            && api.GetDiceResult("Dice") is { } last && last.Total == tenths.Total && last.Rolls.SequenceEqual(tenths.Rolls));

        // (copies each with their own look and time are the model's checks: here no file is put in Assets/)
        var looks = 0;
        var noImage = false;
        try { api.AddImages("Bouncing Images", "Images/sa-test-not-there.png", 5, () => { looks++; return new PartyLook(Size: 100, Seconds: 10); }); }
        catch (StreamAssistException ex) { noImage = ex.Message.Contains("no file"); }
        var badCount = false;
        try { api.AddImages("Bouncing Images", "Images/x.png", 0); }
        catch (StreamAssistException) { badCount = true; }
        api.SetParty("Bouncing Images", new PartyChanges { SpeedMultiplier = 2 });
        Check("widgets api: AddImages asks for each copy's look and needs its file to be there, 0 copies is an error; the party's settings can be set",
            looks == 5 && noImage && badCount && party.Items.Count == 0 && party.SpeedMultiplier == 2);

        config.TryAddWidget(WidgetKind.Meter, 6, out var foundMeter);
        var meter = (MeterWidget)foundMeter;
        var meterSteps = api.ChangeMeter("Meter", 2) == 2 && api.ChangeMeter("Meter", 99) == meter.Steps && api.GetMeter("Meter") == meter.Steps;
        api.SetMeter("Meter", 0);
        var badLevel = false;
        try { api.SetMeter("Meter", meter.Steps + 1); }
        catch (StreamAssistException) { badLevel = true; }
        var notMeter = false;
        try { api.ChangeMeter("Dice", 1); }
        catch (StreamAssistException) { notMeter = true; }
        Check("widgets api: a meter goes up and down, stopping when full; setting it past full is an error, so is a widget that isn't a meter",
            meterSteps && meter.Level == 0 && badLevel && notMeter);

        api.SetPlacement("Meter", new PlacementChanges { X = 50, Rotation = 30 });
        var placed = api.GetPlacement("Meter");
        var badPlace = false;
        try { api.SetPlacement("Meter", new PlacementChanges { Width = 0 }); }
        catch (StreamAssistException) { badPlace = true; }
        config.TryAddCanvas("Other", out _);
        api.MoveToCanvas("Meter", "other");
        var noCanvas = false;
        try { api.MoveToCanvas("Meter", "Nowhere"); }
        catch (StreamAssistException ex) { noCanvas = ex.Message.Contains("no canvas"); }
        Check("widgets api: a widget's place is read and changed (only what's given), a bad size is an error; it moves to another canvas by name",
            placed is { X: 50, Rotation: 30, Width: 200, Height: 480, FillsCanvas: false, Canvas: "Main" } && badPlace && meter.Box.Width == 200
            && api.GetPlacement("Meter").Canvas == "Other" && noCanvas);

        api.SetPlacement("Meter", new PlacementChanges { FillsCanvas = false, Width = 400 }, "alarm");
        var noRegion = false;
        try { api.GetPlacement("Meter", "Siren"); }
        catch (StreamAssistException ex) { noRegion = ex.Message.Contains("no region 'Siren'"); }
        var oneRegion = false;
        try { api.GetPlacement("Dice", "Alarm"); }
        catch (StreamAssistException ex) { oneRegion = ex.Message.Contains("only one region"); }
        Check("widgets api: a region is placed by name (none: the first), an unknown one is an error", meter.BoxOf(1) is { Width: 400, FillsCanvas: false }
            && meter.Box.Width == 200 && api.GetPlacement("Meter", "Alarm").Width == 400 && noRegion && oneRegion);

        var noQueue = false;
        try { api.IsRunning("Mic Bounce"); }
        catch (StreamAssistException ex) { noQueue = ex.Message.Contains("no queue"); }
        Check("widgets api: a widget with no queue says so", noQueue);

        // a widget that stops being in use ends what it had, so nothing waits on it for ever
        var pending = api.SpinWheelAsync("Wheel");
        config.TryRemoveWidget(wheel);
        Check("widgets api: a removed widget's runs end", (await pending.WaitAsync(TimeSpan.FromSeconds(5))).Outcome == RunOutcome.Skipped);

        StreamAssist.Shell.GlobalContext.WidgetsComponentModel = old;
        widgets.Dispose();
    }



    // ---- widget server: a widget's page, and its live connection (a free port, no OBS) ----
    private static async Task WidgetServerChecks()
    {
        var joined = new TaskCompletionSource<string>();
        using var server = new WidgetServer(path => path.StartsWith("/canvas/") ? $"page for {path}" : null, path => path == "Images/a.png" ? (new byte[] { 1, 2, 3 }, "image/png") : null);
        server.Joined += name => joined.TrySetResult(name);

        var probe = new TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        Check("widget server: starts on a free port", server.TryStart(port, out _));
        var taken = new WidgetServer(_ => "", _ => null);
        Check("widget server: a port in use says so", !taken.TryStart(port, out var busy) && busy.Contains("in use"));

        using var http = new HttpClient();
        var page = await http.GetStringAsync(WidgetManager.CanvasUrlOf(port, "Big Canvas"));
        var asset = await http.GetByteArrayAsync($"http://127.0.0.1:{port}/asset/Images/a.png");
        var nothing = await http.GetAsync($"http://127.0.0.1:{port}/asset/Images/none.png");
        Check("widget server: serves a page by its address and its assets", page == "page for /canvas/Big Canvas" && asset.SequenceEqual(new byte[] { 1, 2, 3 })
            && nothing.StatusCode == System.Net.HttpStatusCode.NotFound);

        using var ranged = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/asset/Images/a.png");
        ranged.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1, null);
        var part = await http.SendAsync(ranged);
        Check("widget server: a part of a file when asked (how a video seeks)", part.StatusCode == System.Net.HttpStatusCode.PartialContent
            && (await part.Content.ReadAsByteArrayAsync()).SequenceEqual(new byte[] { 2, 3 }) && part.Content.Headers.ContentRange?.ToString() == "bytes 1-2/3");

        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/canvas/Big%20Canvas"), CancellationToken.None);
        var name = await joined.Task.WaitAsync(TimeSpan.FromSeconds(5));
        server.Send("canvas/big canvas", "{\"type\":\"state\"}");
        var buffer = new byte[256];
        var received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Check("widget server: a page's live connection joins by its key and gets what's sent to it (case ignored)", name == "canvas/Big Canvas"
            && Encoding.UTF8.GetString(buffer, 0, received.Count) == "{\"type\":\"state\"}" && server.OpenNames().SequenceEqual(["canvas/Big Canvas"]));

        server.Stop();
        Check("widget server: stopped, it's not running", !server.IsRunning);
    }
}
