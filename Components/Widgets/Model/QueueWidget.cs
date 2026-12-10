using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Model;



// one spin, drop, alert or clip: waiting its turn in its widget's queue, then running. It's made with everything it
// needs (the widget's settings as they were when it was queued), so nothing changes it once it's queued. Its label is
// what its queue row says (a script's own, the binding's name, "Manual" from its box). WhenStarts / WhenEnds are the
// caller's (a script's task, a block's When Done), called on the UI thread. Its clock (Elapsed) is how far into it it
// is: it stops while its widget is paused, so everything timed by it (a spin's turn, an alert's fade) waits with it. It
// starts below 0 by its Start Delay: the widget already shows it (a wheel's new options, a board's new buckets), and
// everything timed by its clock waits until 0
public abstract class WidgetRun
{
    // private



    private TimeSpan _pausedFor; // all its pauses so far
    private DateTime? _pausedAt; // the one going on



    // public



    public int Id { get; internal set; }
    public string Label { get; }
    public DateTime? StartedAt { get; internal set; } // null while it waits
    public bool IsRunning => StartedAt != null;
    public bool IsPaused => _pausedAt != null;
    public Action? WhenStarts { get; init; }
    public Action<RunOutcome>? WhenEnds { get; init; }

    // work it needs done before it can start (a roll's physics, done in the background from when it's queued): its turn
    // waits for it, and its clock starts once it's done
    public Task? Ready { get; protected set; }

    // seconds it shows before it goes (its widget's Start Delay when it was queued)
    public double StartDelay { get; internal set; }

    // how long it has run, not counting its pauses or its Start Delay (below 0 during that; 0 while it waits)
    public TimeSpan Elapsed => StartedAt is { } started ? (_pausedAt ?? DateTime.UtcNow) - started - _pausedFor - TimeSpan.FromSeconds(StartDelay) : TimeSpan.Zero;



    // constructor



    protected WidgetRun(string label)
    {
        Label = label.Trim() == "" ? "Manual" : label.Trim();
        _pausedFor = TimeSpan.Zero;
        _pausedAt = null;
    }



    // its widget's (only a running one's clock stops)



    internal void Pause()
    {
        if (StartedAt != null && _pausedAt == null) _pausedAt = DateTime.UtcNow;
    }



    internal void Resume()
    {
        if (_pausedAt is not { } at) return;
        _pausedFor += DateTime.UtcNow - at;
        _pausedAt = null;
    }
}



// a widget that runs one thing at a time from a queue (wheels, plinko boards, alerts, clips): a new one waits behind the
// others, and starts once the one before it has ended. The WidgetManager times the one running and calls Finish; Skip
// ends it early, Remove takes a waiting one out (or skips the running one), Clear does both to everything. Paused, the
// running one's clock stops (where the kind can stop it: PausesRuns) and nothing new starts until it's resumed. Turned
// off, it takes nothing new and ends what it had; the queue and its pause only live while the app runs. Its Start Delay
// (saved) is how long each run shows before it goes
public abstract class QueueWidget : WidgetModel
{
    // private



    private readonly List<WidgetRun> _waiting;
    private WidgetRun? _current;
    private int _nextId;
    private double _startSeconds;



    // public



    [JsonIgnore] public WidgetRun? Current => _current;
    [JsonIgnore] public IReadOnlyList<WidgetRun> Waiting => _waiting;
    [JsonIgnore] public IReadOnlyList<WidgetRun> Runs => _current == null ? _waiting.ToList() : [_current, .. _waiting]; // the running one first
    [JsonIgnore] public bool IsRunning => _current != null;
    [JsonIgnore] public bool IsPaused { get; private set; }
    [JsonIgnore] public double StartSeconds => _startSeconds;

    public const double MaxStartSeconds = 60;



    [JsonInclude] [JsonPropertyName("startSeconds")]
    private double JsonStartSeconds
    {
        get => _startSeconds;
        set => _startSeconds = value is >= 0 and <= MaxStartSeconds ? value : 0;
    }

    // whether a running one stops with it (a clip can't: Twitch's player can't be paused from outside, so it plays on and
    // only the queue waits)
    [JsonIgnore] public virtual bool PausesRuns => true;



    // events



    public event Action? QueueChanged; // one was queued, started, ended or taken out
    public event Action<WidgetRun>? RunStarted;
    public event Action<WidgetRun, RunOutcome>? RunEnded;
    public event Action? PausedChanged;



    // constructor



    protected QueueWidget()
    {
        _waiting = [];
        _current = null;
        _nextId = 0;
        _startSeconds = 0;
    }



    // public api



    // paused: the running one stops where it is (its clock, its picture and sound), nothing new starts; resumed, both go on
    public void SetIsPaused(bool isPaused)
    {
        if (isPaused == IsPaused) return;

        IsPaused = isPaused;
        if (_current != null && PausesRuns)
        {
            if (isPaused) _current.Pause();
            else _current.Resume();
        }
        PausedChanged?.Invoke();
        RaiseDrawChanged();
        StartNext(); // resumed with nothing running: the next one's turn (raises QueueChanged either way)
    }



    // how long each run queued from now on shows before it goes (a running or waiting one keeps its own)
    public bool TrySetStartSeconds(double seconds)
    {
        if (!(seconds >= 0 && seconds <= MaxStartSeconds))
        {
            AppLog.WriteError($"can't set {Kind.ToString().ToLowerInvariant()} '{Name}' start delay to {seconds}, it's 0 to {MaxStartSeconds} seconds");
            return false;
        }
        if (seconds == _startSeconds) return true;

        _startSeconds = seconds;
        RaiseSettingsChanged();
        return true;
    }



    // ends the running one early; the next one starts (once it's resumed, while paused)
    public void Skip()
    {
        if (_current != null) End(_current, RunOutcome.Skipped);
    }



    // a waiting one taken out, or the running one skipped. False if it isn't in the queue any more
    public bool TryRemove(WidgetRun run)
    {
        if (run == _current)
        {
            End(run, RunOutcome.Skipped);
            return true;
        }

        if (!_waiting.Remove(run)) return false;
        run.WhenEnds?.Invoke(RunOutcome.Removed);
        QueueChanged?.Invoke();
        return true;
    }



    // every waiting one taken out, then the running one ended
    public void Clear()
    {
        var waiting = _waiting.ToList();
        _waiting.Clear();
        foreach (var run in waiting) run.WhenEnds?.Invoke(RunOutcome.Removed);
        if (_current != null) End(_current, RunOutcome.Skipped);
        else if (waiting.Count > 0) QueueChanged?.Invoke();
    }



    // the running one has got to its end (the WidgetManager; the tests). Only that one: an old one's timing doesn't end a newer one
    public void Finish(WidgetRun run, RunOutcome outcome = RunOutcome.Finished)
    {
        if (run == _current) End(run, outcome);
    }



    // protected



    // queued (started now if nothing's running). False while it's off (quietly: nothing to say)
    protected bool TryQueue(WidgetRun run)
    {
        if (IsDisabled) return false;

        run.Id = ++_nextId;
        run.StartDelay = _startSeconds;
        _waiting.Add(run);
        if (_current == null) StartNext();
        else QueueChanged?.Invoke();
        return true;
    }



    // the kind's own work as one starts (e.g. a wheel picks its winner) and ends (e.g. a plinko board clears its balls)
    protected virtual void OnRunStarting(WidgetRun run) { }
    protected virtual void OnRunEnding(WidgetRun run, RunOutcome outcome) { }



    // turned off: everything it had ends
    protected override void OnDisabledChanged(bool isDisabled)
    {
        if (isDisabled) Clear();
    }



    // helpers



    private void StartNext()
    {
        if (_current != null || _waiting.Count == 0 || IsPaused)
        {
            QueueChanged?.Invoke();
            return;
        }

        var run = _waiting[0];
        if (run.Ready is { IsCompleted: false } ready)
        {
            ready.ContinueWith(_ => UiThread.Post(StartNext), TaskScheduler.Default); // still getting ready: its turn once it is
            QueueChanged?.Invoke();
            return;
        }
        _waiting.RemoveAt(0);
        _current = run;
        run.StartedAt = DateTime.UtcNow;
        OnRunStarting(run);
        RunStarted?.Invoke(run);
        QueueChanged?.Invoke();
        RaiseDrawChanged();
        run.WhenStarts?.Invoke();
    }



    private void End(WidgetRun run, RunOutcome outcome)
    {
        _current = null;
        OnRunEnding(run, outcome);
        RunEnded?.Invoke(run, outcome);
        run.WhenEnds?.Invoke(outcome);
        RaiseDrawChanged();
        StartNext();
    }



    // disposal: everything it had ends (so nothing waits on it for ever)



    public override void Dispose() => Clear();
}
