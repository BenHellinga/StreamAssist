using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Components.Dashboard.Model;



// the Dashboard tab: what a streamer watches during the stream, as docks laid out in regions (see
// DashboardConfigModel), one config in use at a time. Blocks find a dock by name (TryFindDock): a built-in one (Timers,
// TTS, Sounds: the app's, there whatever config is in use, where things sent to no dock go), or one of the config in
// use. Timers and indicator states live on their dock, only while the app runs
public sealed class DashboardComponentModel : IDisposable
{
    // private



    private readonly ConfigSet<DashboardConfigModel> _configs;
    private readonly List<DockModel> _builtIn; // DockModel.BuiltIns, in that order
    private readonly TimersModel _backgroundTimers; // timers sent to No Dock: nothing shows or changes them, they just end



    // public



    [JsonIgnore] public ConfigSet<DashboardConfigModel> Configs => _configs;
    [JsonIgnore] public DashboardConfigModel? Config => _configs.Selected;
    [JsonIgnore] public IReadOnlyList<DockModel> BuiltInDocks => _builtIn;
    [JsonIgnore] public DockModel TimersDock => _builtIn[0]; // a timer with no dock
    [JsonIgnore] public DockModel TtsDock => _builtIn[1]; // speech with no dock
    [JsonIgnore] public DockModel SoundsDock => _builtIn[2]; // a sound with no dock
    [JsonIgnore] public DockModel AppConsoleDock => _builtIn[3]; // the app console's lines
    [JsonIgnore] public TimersModel BackgroundTimers => _backgroundTimers;



    // json



    [JsonInclude] [JsonPropertyName("configs")]
    private List<DashboardConfigModel> JsonConfigs
    {
        get => _configs.Items.ToList();
        set
        {
            _configs.LoadItems(value);
            foreach (var config in _configs.Items) config.AttachBuiltIn(_builtIn);
        }
    }

    // the built-in docks' own settings (on / off, a sound dock's Wait Until Done); one missing or of the wrong kind
    // starts as new, their names are fixed
    [JsonInclude] [JsonPropertyName("builtInDocks")]
    private List<DockModel> JsonBuiltInDocks
    {
        get => _builtIn;
        set
        {
            for (var i = 0; i < DockModel.BuiltIns.Count; i++)
            {
                var builtIn = DockModel.BuiltIns[i];
                if (value.FirstOrDefault(d => d.Id == builtIn.Id && d.Kind == builtIn.Kind) is not { } loaded) continue;

                loaded.ResetBuiltIn(builtIn);
                _builtIn[i].Changed -= OnBuiltInChanged;
                _builtIn[i].Dispose();
                _builtIn[i] = loaded;
                loaded.Changed += OnBuiltInChanged;
            }
            foreach (var unused in value.Where(d => !_builtIn.Contains(d))) unused.Dispose();
        }
    }

    [JsonInclude] [JsonPropertyName("selectedConfig")]
    private string? JsonSelectedConfig
    {
        get => _configs.SelectedName;
        set => _configs.LoadSelected(value);
    }



    // events



    public event Action? Changed; // anything saved changed



    // constructor



    public DashboardComponentModel()
    {
        _configs = new("dashboard config", () => new DashboardConfigModel());
        _builtIn = DockModel.BuiltIns.Select(DockModel.CreateBuiltIn).ToList();
        _backgroundTimers = new();

        _configs.Changed += OnConfigsChanged;
        _configs.Added += OnConfigAdded;
        foreach (var dock in _builtIn) dock.Changed += OnBuiltInChanged;
    }



    // public api



    // every button's binding in the config in use, e.g. for a script finding one by label
    public IEnumerable<BindableModel> BindablesInUse() =>
        _configs.Selected?.Docks.SelectMany(dock => dock.Buttons.Rows).Select(button => button.Bindable).OfType<BindableModel>() ?? [];



    // a dock by name, which must be of this kind: a built-in one, or one of the config in use (the error is for the
    // block to log, it starts it with its own name)
    // whether there's a dock by that name (any kind): a built-in one, or the config in use's own
    public bool HasDock(string name) =>
        !DockModel.IsNoDock(name) && (_builtIn.Any(d => string.Equals(d.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) || Config?.FindDock(name) != null);



    public bool TryFindDock(string name, DockKind kind, out DockModel dock, out string error)
    {
        dock = null!;
        error = "";

        if (DockModel.IsNoDock(name))
        {
            error = $"'{DockModel.NoDock}' isn't a dock (what's sent there runs where nothing can find it)";
            return false;
        }

        var found = _builtIn.FirstOrDefault(d => string.Equals(d.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (found == null && Config == null)
        {
            error = $"no dock '{name.Trim()}' (no dashboard config)";
            return false;
        }

        found ??= Config!.FindDock(name);
        if (found == null)
        {
            error = $"no dock '{name.Trim()}'";
            return false;
        }

        if (found.Kind != kind)
        {
            error = $"dock '{found.Name}' isn't {KindWithArticle(kind)}";
            return false;
        }

        dock = found;
        return true;
    }



    // where a sound goes (Play Sound, Speak Text): the named sound dock's queue, with no name the built-in one for it
    // (Sounds or TTS), or null for No Dock (it plays straight away, over anything else, and can't be stopped)
    public bool TryFindSoundQueue(string name, DockModel fallback, out SoundsModel? sounds, out string error)
    {
        sounds = fallback.Sounds;
        error = "";
        if (name.Trim() == "") return true;
        if (DockModel.IsNoDock(name))
        {
            sounds = null;
            return true;
        }
        if (!TryFindDock(name, DockKind.Sound, out var dock, out error)) return false;

        sounds = dock.Sounds;
        return true;
    }



    // a console dock of the config in use, by name (Dock Message)
    public bool TryWriteToDock(string name, string message, out string error) => TryWriteToDock(name, message, true, out error);

    public bool TryWriteToDock(string name, string message, bool timestamp, out string error)
    {
        if (!TryFindDock(name, DockKind.Console, out var dock, out error)) return false;
        if (dock == AppConsoleDock)
        {
            error = $"dock '{dock.Name}' is the app console (App Console Message writes there)";
            return false;
        }

        dock.WriteLine(message, timestamp);
        return true;
    }



    public bool TryClearDock(string name, out string error)
    {
        if (!TryFindDock(name, DockKind.Console, out var dock, out error)) return false;

        dock.ClearLines();
        return true;
    }



    // every timer dock's timers, in every config (a config not in use keeps its timers running), the built-in one, and
    // the ones sent to No Dock
    public List<TimersModel> AllTimers() =>
        [.. _configs.Items.SelectMany(c => c.Docks).Where(d => d.Kind == DockKind.Timer).Select(d => d.Timers), TimersDock.Timers, _backgroundTimers];



    // the TimerManager's tick
    public void FinishDueTimers()
    {
        foreach (var timers in AllTimers())
            timers.FinishDue();
    }



    // a Start Timer block went: wherever its timers are, nothing is left to run when they end
    public void KillTimersOwnedBy(object owner)
    {
        foreach (var timers in AllTimers())
            timers.KillOwnedBy(owner);
    }



    // helpers



    private static string KindWithArticle(DockKind kind) => kind switch
    {
        DockKind.Console => "a console",
        DockKind.Timer => "a timer dock",
        DockKind.Sound => "a sound dock",
        DockKind.Button => "a button dock",
        DockKind.Indicator => "an indicator dock",
        DockKind.ChatCursor => "the chat cursor",
        _ => "a variable dock",
    };



    private void OnConfigsChanged() => Changed?.Invoke();



    private void OnConfigAdded(DashboardConfigModel config) => config.AttachBuiltIn(_builtIn);



    private void OnBuiltInChanged() => Changed?.Invoke();



    // disposal



    public void Dispose()
    {
        _configs.Changed -= OnConfigsChanged;
        _configs.Added -= OnConfigAdded;
        _configs.Dispose();
        foreach (var dock in _builtIn)
        {
            dock.Changed -= OnBuiltInChanged;
            dock.Dispose();
        }
        _backgroundTimers.Dispose();
    }
}
