using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Dashboard.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Shell;

namespace StreamAssist.Tests;



// engine checks: undo / redo (UndoHistory over the tabs' config sets)
internal static partial class EngineChecks
{
    // ---- undo: a config put back as it was, as a switch would; redo; drags held as one step; scripts and session state kept ----
    private static void UndoChecks()
    {
        var widgets = new WidgetsComponentModel();
        widgets.Configs.TryCreate("Default");
        var config = widgets.Config!;
        config.TryAddWidget(WidgetKind.Meter, 0, out var added);
        var meter = (MeterWidget)added;

        using var history = new UndoHistory();
        history.Track(widgets.Configs);
        var switched = 0;
        widgets.Configs.SelectedChanged += (_, _) => switched++;

        config.TryRenameWidget(meter, "Chudometer");
        meter.ChangeLevel(3); // session-only: not a step, and kept through the undo
        history.Undo();
        var undone = widgets.Config!;
        Check("undo: the config is put back as it was, a new one swapped in the way a config switch does", undone != config && switched == 1
            && undone.FindWidget("Meter") is MeterWidget { Level: 3 } && undone.FindWidget("Chudometer") == null && widgets.Configs.Items.Single() == undone);

        history.Redo();
        Check("redo: the change is back", widgets.Config!.FindWidget("Chudometer") is MeterWidget { Level: 3 } && !history.CanRedo);

        // a drag: many changes while it's held, one step
        var dragged = widgets.Config!.FindWidget("Chudometer")!;
        var before = dragged.Box;
        history.Hold();
        for (var x = 0; x < 50; x++) dragged.TrySetBox(before with { X = x * 10 });
        history.Release();
        history.Undo();
        Check("undo: a drag is one step", widgets.Config!.FindWidget("Chudometer")!.Box == before);
        history.Undo();
        Check("undo: then the step before it", widgets.Config!.FindWidget("Meter") != null && !history.CanUndo);

        var current = widgets.Config!.FindWidget("Meter")!;
        current.TrySetBox(current.Box with { Y = 5 });
        history.Undo();
        history.Redo();
        Check("undo: a new change after undoing leaves nothing older to redo", !history.CanRedo && widgets.Config!.FindWidget("Meter")!.Box.Y == 5);
        widgets.Dispose();

        // a dashboard config: its running timers carry on in the restored dock
        var dashboard = new DashboardComponentModel();
        dashboard.Configs.TryCreate("Default");
        var board = dashboard.Configs.Selected!;
        board.TryAddDock("Timer", DockKind.Timer);
        var dock = board.Docks.Single(d => d.Name == "Timer");
        var ended = false;
        dock.Timers.TryStart("Goose", TimeSpan.FromSeconds(10), TimerRepeat.Restart, () => ended = true, null, out _);
        board.TryAddDock("Buttons", DockKind.Button);
        var button = board.Docks.Single(d => d.Name == "Buttons").Buttons.Rows[0];
        button.SetName("Go");
        var bindable = new BindableModel();
        button.TryBind(bindable);
        bindable.SwitchToCSharp();
        var scriptId = bindable.ScriptId;

        using var boardHistory = new UndoHistory();
        boardHistory.Track(dashboard.Configs);
        board.TryRenameDock(dock, "Timers 2");
        boardHistory.Undo();
        var restored = dashboard.Configs.Selected!.Docks.Single(d => d.Kind == DockKind.Timer);
        Check("undo: its bindings keep their script files (not copies)", dashboard.Configs.Selected!.FindDock("Buttons")!.Buttons.Rows[0].Bindable?.ScriptId == scriptId);
        Check("undo: a dock's running timers carry on in the restored one (and still run their end)", restored != dock && restored.Name == "Timer"
            && restored.Timers.Timers.Single().Name == "Goose" && !ended && dock.Timers.Timers.Count == 0);
        dashboard.Dispose();
    }
}
