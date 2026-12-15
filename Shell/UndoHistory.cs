using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using StreamAssist.Components.Blocks.Model;

namespace StreamAssist.Shell;



// one thing Ctrl+Z / Ctrl+Y can put back: applying it does it and gives the step that takes it back again (so undoing
// gives the redo, and the other way round), or null if it can't any more (e.g. its row was deleted since), and the
// history moves on to the next one. A new kind of undoable change is a new IUndoStep, recorded where the UI makes it
public interface IUndoStep
{
    IUndoStep? Apply();
}



// several steps that are one change (e.g. a row added with its first value): applied in order, its reverse is theirs
// backwards. One that can't be applied any more is left out, none = the whole step can't
public sealed class UndoSteps(IReadOnlyList<IUndoStep> steps) : IUndoStep
{
    public IUndoStep? Apply()
    {
        var reverse = new List<IUndoStep>();
        foreach (var step in steps)
            if (step.Apply() is { } undone) reverse.Insert(0, undone);
        return reverse.Count == 0 ? null : reverse.Count == 1 ? reverse[0] : new UndoSteps(reverse);
    }
}



// Ctrl+Z / Ctrl+Y, one history for the whole app, silently, of what's done in the app (not by runs or chat). Two kinds
// of step so far:
//   configs (Input, Chat, Events, Dashboard, Widgets, Scripts, Themes): a config's saved JSON from before a change, taken
//   once it's been quiet a moment (typing, dragging and a burst of changes are one step); undoing puts it back the way
//   a config switch does (ConfigSet.TryRestore), so whatever shows or runs it takes the restored one
//   anything else the UI records (Record), e.g. table edits (DataEdits): it knows how to put itself back
// Not undone: connections, ports, window layout, a table's columns, a script's text, a config being made, deleted or switched
public sealed class UndoHistory : IDisposable
{
    // constants



    private const int MaxSteps = 100; // each way
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700); // this quiet after a change, it's a step



    // private



    // the config named Name in Set was Json: applying it puts that back, its reverse is what it was just before
    private sealed record ConfigStep(UndoHistory History, IUndoableConfigSet Set, string Name, string Json) : IUndoStep
    {
        public IUndoStep? Apply() => History.Restore(this);
    }

    private sealed class Watched(IUndoableConfigSet set, string json, Action handler)
    {
        public IUndoableConfigSet Set { get; } = set;
        public string Json { get; set; } = json; // as it was after its last step (or when it was first seen)
        public Action Handler { get; } = handler;
    }



    private readonly List<IUndoableConfigSet> _sets;
    private readonly Dictionary<INamedConfig, Watched> _watched;
    private readonly HashSet<INamedConfig> _changed; // changed since their last step
    private readonly List<IUndoStep> _undo; // newest last
    private readonly List<IUndoStep> _redo;
    private readonly DispatcherTimer _settle;
    private int _holds;
    private bool _isRestoring;



    // constructor



    public UndoHistory()
    {
        _sets = [];
        _watched = [];
        _changed = [];
        _undo = [];
        _redo = [];
        _settle = new DispatcherTimer { Interval = Settle };
        _settle.Tick += OnSettled;
    }



    // public api



    public bool CanUndo => _undo.Count > 0 || _changed.Count > 0;
    public bool CanRedo => _redo.Count > 0;



    // a tab's configs, as they are now (call once they're loaded)
    public void Track(IUndoableConfigSet set)
    {
        _sets.Add(set);
        foreach (var config in set.Configs) Watch(set, config);
        set.ConfigAdded += OnConfigAdded;
        set.ConfigRemoved += OnConfigRemoved;
    }



    // while something is being dragged (a widget on its canvas), its changes wait for it to be let go: one step
    public void Hold() => _holds++;



    public void Release()
    {
        if (_holds == 0) return;
        _holds--;
        if (_holds == 0 && _changed.Count > 0) RestartSettle();
    }



    public void Undo() => Move(_undo, _redo);



    public void Redo() => Move(_redo, _undo);



    // something the UI just did, as the step that takes it back (configs are watched, everything else is recorded);
    // what changed a moment before comes first, and nothing undone can be redone any more
    public void Record(IUndoStep undo)
    {
        CommitChanges();
        Push(_undo, undo);
        _redo.Clear();
    }



    // helpers



    // applies the newest step of one list, its reverse going on the other list. A step that can't be applied any more
    // (its config or row was deleted since) is dropped and the next one gets a turn
    private void Move(List<IUndoStep> from, List<IUndoStep> to)
    {
        CommitChanges(); // what changed a moment ago is the newest step
        while (from.Count > 0)
        {
            var step = from[^1];
            from.RemoveAt(from.Count - 1);
            if (step.Apply() is not { } reverse) continue;

            Push(to, reverse);
            return;
        }
    }



    // puts a config back as it was, null if it's gone or refused; the reverse is how it was just before
    private IUndoStep? Restore(ConfigStep step)
    {
        if (step.Set.FindConfig(step.Name) is not { } config || !_watched.TryGetValue(config, out var watched)) return null;

        var now = watched.Json;
        _isRestoring = true;
        try
        {
            if (!step.Set.TryRestore(step.Name, step.Json)) return null;
        }
        finally
        {
            _isRestoring = false;
        }

        return step with { Json = now };
    }



    private void Watch(IUndoableConfigSet set, INamedConfig config)
    {
        if (_watched.ContainsKey(config)) return;

        void Handler() => OnConfigChanged(config);
        _watched[config] = new Watched(set, set.Snapshot(config), Handler);
        config.Changed += Handler;
    }



    private void OnConfigAdded(INamedConfig config)
    {
        if (_sets.FirstOrDefault(s => s.FindConfig(config.Name) == config) is { } set) Watch(set, config);
    }



    private void OnConfigRemoved(INamedConfig config)
    {
        if (!_watched.Remove(config, out var watched)) return;
        config.Changed -= watched.Handler;
        _changed.Remove(config);
    }



    private void OnConfigChanged(INamedConfig config)
    {
        if (_isRestoring) return; // the restore itself, and what it sets off: not a step
        _changed.Add(config);
        if (_holds == 0) RestartSettle();
    }



    private void RestartSettle()
    {
        _settle.Stop();
        _settle.Start();
    }



    private void OnSettled(object? sender, EventArgs e)
    {
        _settle.Stop();
        if (_holds == 0) CommitChanges();
    }



    // each changed config's state before its changes becomes a step (if it really is different: e.g. something turned
    // on and off again isn't one); a new step means what was undone can't be redone any more
    private void CommitChanges()
    {
        _settle.Stop();
        foreach (var config in _changed)
        {
            if (!_watched.TryGetValue(config, out var watched)) continue;
            var json = watched.Set.Snapshot(config);
            if (json == watched.Json) continue;

            Push(_undo, new ConfigStep(this, watched.Set, config.Name, watched.Json));
            _redo.Clear();
            watched.Json = json;
        }
        _changed.Clear();
    }



    private static void Push(List<IUndoStep> steps, IUndoStep step)
    {
        steps.Add(step);
        if (steps.Count > MaxSteps) steps.RemoveAt(0);
    }



    // disposal



    public void Dispose()
    {
        _settle.Stop();
        _settle.Tick -= OnSettled;
        foreach (var set in _sets)
        {
            set.ConfigAdded -= OnConfigAdded;
            set.ConfigRemoved -= OnConfigRemoved;
        }
        foreach (var (config, watched) in _watched) config.Changed -= watched.Handler;
        _watched.Clear();
    }
}
