using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using StreamAssist.Components.Blocks.Model;

namespace StreamAssist.Shell;



// Ctrl+Z / Ctrl+Y for every tab's configs (Input, Chat, Events, Dashboard, Widgets, Scripts, Themes), one history for all of
// them, silently. A step is a config's saved JSON from before a change: once a config has been quiet a moment (typing,
// dragging and a burst of changes are one step), what it was is kept. Undoing puts that back the way a config switch
// does (ConfigSet.TryRestore), so whatever shows or runs it takes the restored one. Not undone: what isn't in a config
// (connections, ports, window layout), the Data tab (data.db), a script's text, a config being made, deleted or switched
public sealed class UndoHistory : IDisposable
{
    // constants



    private const int MaxSteps = 100; // each way
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(700); // this quiet after a change, it's a step



    // private



    // the config named Name in Set was Json
    private sealed record Step(IUndoableConfigSet Set, string Name, string Json);

    private sealed class Watched(IUndoableConfigSet set, string json, Action handler)
    {
        public IUndoableConfigSet Set { get; } = set;
        public string Json { get; set; } = json; // as it was after its last step (or when it was first seen)
        public Action Handler { get; } = handler;
    }



    private readonly List<IUndoableConfigSet> _sets;
    private readonly Dictionary<INamedConfig, Watched> _watched;
    private readonly HashSet<INamedConfig> _changed; // changed since their last step
    private readonly List<Step> _undo; // newest last
    private readonly List<Step> _redo;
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



    // helpers



    // takes the newest step from one list and puts it back, the config's state before that going on the other list.
    // A step whose config was deleted since is dropped
    private void Move(List<Step> from, List<Step> to)
    {
        CommitChanges(); // what changed a moment ago is the newest step
        while (from.Count > 0)
        {
            var step = from[^1];
            from.RemoveAt(from.Count - 1);
            if (step.Set.FindConfig(step.Name) is not { } config || !_watched.TryGetValue(config, out var watched)) continue;

            var now = watched.Json;
            _isRestoring = true;
            try
            {
                if (!step.Set.TryRestore(step.Name, step.Json)) continue;
            }
            finally
            {
                _isRestoring = false;
            }

            Push(to, step with { Json = now });
            return;
        }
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

            Push(_undo, new Step(watched.Set, config.Name, watched.Json));
            _redo.Clear();
            watched.Json = json;
        }
        _changed.Clear();
    }



    private static void Push(List<Step> steps, Step step)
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
