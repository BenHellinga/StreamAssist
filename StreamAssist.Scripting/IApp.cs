using System.Collections.Generic;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>The app itself: its console, configs and the Scripts tab.</summary>
public interface IApp
{
    /// <summary>
    /// Prints a line in the app console (on the left), like the App Console Message block. To see what a script is doing,
    /// <c>Print</c> writes in its own Output instead (the bottom panel).
    /// </summary>
    void Log(string message);

    /// <summary>
    /// Switches a tab to its config with this name (case ignored), as if it was picked in the tab's config bar.
    /// Already in use: nothing happens.
    /// </summary>
    void SetConfig(ConfigTab tab, string name);

    /// <summary>The name of the config a tab is using, null if it has none.</summary>
    string? GetConfig(ConfigTab tab);

    /// <summary>
    /// Turns a binding on (green), off (red, it doesn't run) or toggles it, like its on/off button; it stays that way
    /// after the app restarts. It's found by its label (the name typed on its key, command or bind box, case ignored) in
    /// the configs in use on every tab: no binding with that label, or more than one, is an error.
    /// </summary>
    void SetBindingOn(string label, Switch change);

    /// <summary>Whether the binding with this label is on (found like <see cref="SetBindingOn"/>).</summary>
    bool IsBindingOn(string label);

    /// <summary>
    /// Runs a script from the Scripts tab (the config in use) by name, with this run's parameters plus
    /// <paramref name="parameters"/>, and waits until it's done. False if it didn't run (it's off or empty).
    /// </summary>
    Task<bool> RunScriptAsync(string name, IReadOnlyDictionary<string, string>? parameters = null);

    /// <summary>Starts a script from the Scripts tab and carries on straight away. False if it didn't start.</summary>
    bool StartScript(string name, IReadOnlyDictionary<string, string>? parameters = null);

    /// <summary>
    /// Takes a lock by name (any name you like, case ignored) until it's disposed; another run asking for the same
    /// name waits until it's let go (at most the binding's Lock wait, then fails). Only runs that ask for it wait, so
    /// it's for your own things, e.g. a static field two runs of the same script change, or steps in OBS two scripts
    /// shouldn't do at the same time.
    /// <code>using (await App.LockAsync("score")) { ... }</code>
    /// </summary>
    Task<HeldLock> LockAsync(string name);
}



/// <summary>A tab with configs.</summary>
public enum ConfigTab { Input, Chat, Events, Dashboard, Scripts, Themes }
