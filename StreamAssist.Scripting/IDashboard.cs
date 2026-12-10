using System;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// The Dashboard's docks, found by name in the dashboard config in use. An unknown dock, a dock of another kind, or a
/// missing indicator row is an error (a <see cref="StreamAssistException"/>). A turned-off dock quietly takes no changes.
/// Timers, indicators and sounds only last while the app runs.
/// </summary>
public interface IDashboard
{
    // console docks



    /// <summary>Writes a line in a console dock (not the app console), with the time in front unless <paramref name="timestamp"/> is false.</summary>
    void WriteToDock(string dock, string message, bool timestamp = true);

    /// <summary>Empties a console dock.</summary>
    void ClearDock(string dock);

    /// <summary>Whether the dashboard config in use has a dock with this name (any kind; built-in ones too).</summary>
    bool HasDock(string dock);



    // indicator docks



    /// <summary>Whether one of an indicator dock's indicators is on (one never set counts as off).</summary>
    bool IsIndicatorOn(string dock, string indicator);

    /// <summary>Turns an indicator on (green), off (red) or toggles it (one never set turns on).</summary>
    void SetIndicator(string dock, string indicator, Switch change);



    // timers



    /// <summary>
    /// Starts a timer and carries on straight away, on that timer dock (where it can be paused or stopped); with none on
    /// the built-in Timers dock (it runs even while that isn't on the dashboard). <see cref="Docks.None"/> runs it in the
    /// background, where nothing shows or stops it. <paramref name="whenDone"/> runs when it runs out (or is finished
    /// early); <paramref name="repeat"/> starts it again each time it ends.
    /// </summary>
    void StartTimer(string? dock, string name, double seconds, Func<Task>? whenDone = null, TimerIfRunning ifRunning = TimerIfRunning.Restart, bool repeat = false);

    /// <summary>Pauses (On), resumes (Off) or toggles every running timer with this name on a timer dock.</summary>
    void SetTimersPaused(string dock, string name, Switch change);

    /// <summary>Stops every running timer with this name: finished now (their whenDone runs) or cancelled (it doesn't).</summary>
    void StopTimers(string dock, string name, bool runWhenDone = true);

    /// <summary>Seconds a timer has left (the soonest if several share the name), 0 if none is running.</summary>
    double TimerSecondsLeft(string dock, string name);

    /// <summary>
    /// A running timer as it is right now (the one ending soonest if several share the name), null if none is running.
    /// A paused one is still running: it has time left and carries on when it's resumed.
    /// </summary>
    TimerInfo? GetTimer(string dock, string name);



    // sound docks



    /// <summary>Skips the sound playing on a sound dock (the next one starts).</summary>
    void SkipSound(string dock);

    /// <summary>Stops the sound playing on a sound dock and every one waiting.</summary>
    void StopSounds(string dock);
}



/// <summary>What starting a timer does when one with that name is already running.</summary>
public enum TimerIfRunning
{
    /// <summary>Starts it over with the new time.</summary>
    Restart,

    /// <summary>Adds the time to the one running.</summary>
    AddTime,

    /// <summary>Leaves the running one as it is.</summary>
    Ignore,

    /// <summary>Starts another one alongside it.</summary>
    RunAnother,
}



/// <summary>
/// A running timer when it was read: <see cref="SecondsLeft"/> of <see cref="TotalSeconds"/> (its length, more after
/// added time), whether it's paused, and whether it starts again each time it ends.
/// </summary>
public sealed record TimerInfo(string Name, double SecondsLeft, double TotalSeconds, bool IsPaused, bool Repeats);
