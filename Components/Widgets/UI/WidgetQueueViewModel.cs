using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



// a queue widget's Queue heading in its box (wheel spins, plinko drops, alerts, clips): pause (play while paused), next
// (skips the running one) and stop (clears the queue), like a timer dock's, then Add to Queue (a run with the box's
// settings, labelled Manual) and either Parameters (shows the box's run settings, which every run starts from and a
// script's changes are saved into) or a box typed into for Add to Queue (a clip's channel), and the widget's Start Delay
// (how long each run shows before it goes: with the parameters, or always if it has none). Its List is the runs, shown
// under the box's divider
public sealed partial class WidgetQueueViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly QueueWidget _widget;
    private readonly Action<string> _add; // the box's own: queues one (given the typed input)

    [ObservableProperty] private bool _isEmpty; // next and stop dimmed
    [ObservableProperty] private bool _isPaused; // pause shows play
    [ObservableProperty] private bool _isDisabled; // add to queue dimmed: it'd be ignored
    [ObservableProperty] private bool _isParametersOpen;
    [ObservableProperty] private string _input;
    [ObservableProperty] private string _startSecondsInput;



    // public



    public WidgetQueueListViewModel List { get; }
    public bool HasParameters { get; }
    public string InputPlaceholder { get; } // empty: no box
    public bool HasInput => InputPlaceholder != "";



    // constructor



    public WidgetQueueViewModel(QueueWidget widget, string runningText, Action<string> add, bool hasParameters = true, string inputPlaceholder = "")
    {
        _widget = widget;
        _add = add;
        _input = "";
        _startSecondsInput = Format(widget.StartSeconds);
        HasParameters = hasParameters;
        InputPlaceholder = inputPlaceholder;
        List = new(widget, runningText);
        Sync();

        _widget.QueueChanged += Sync;
        _widget.PausedChanged += Sync;
        _widget.IsDisabledChanged += OnWidgetIsDisabledChanged;
        _widget.SettingsChanged += OnWidgetSettingsChanged;
    }



    // user actions



    [RelayCommand] private void OnPausePressed() => _widget.SetIsPaused(!_widget.IsPaused);



    [RelayCommand] private void OnNextPressed() => _widget.Skip();



    [RelayCommand] private void OnStopPressed() => _widget.Clear();



    // the typed input is kept, for another
    [RelayCommand] private void OnAddPressed() => _add(Input);



    [RelayCommand] private void OnParametersTogglePressed() => IsParametersOpen = !IsParametersOpen;



    // the start delay box, left: applied, or put back if it's refused
    public void Commit()
    {
        var ok = double.TryParse(StartSecondsInput.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && _widget.TrySetStartSeconds(seconds);
        if (!ok || StartSecondsInput != Format(_widget.StartSeconds)) StartSecondsInput = Format(_widget.StartSeconds);
    }



    // model events



    private void Sync()
    {
        IsEmpty = _widget.Runs.Count == 0;
        IsPaused = _widget.IsPaused;
        IsDisabled = _widget.IsDisabled;
    }



    private void OnWidgetIsDisabledChanged(bool _) => Sync();



    private void OnWidgetSettingsChanged() => StartSecondsInput = Format(_widget.StartSeconds); // a script set it



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);



    // disposal



    public override void Dispose()
    {
        _widget.QueueChanged -= Sync;
        _widget.PausedChanged -= Sync;
        _widget.IsDisabledChanged -= OnWidgetIsDisabledChanged;
        _widget.SettingsChanged -= OnWidgetSettingsChanged;
        List.Dispose();
    }
}



// a queue widget's runs: the one running first, then the waiting ones in turn, like a sound dock's: label | what it's
// doing (Spinning, Paused, Waiting...) | remove (the running one: skip). Nothing in it can be changed, only taken out
public sealed partial class WidgetQueueListViewModel : ViewModelBase
{
    // private



    private readonly QueueWidget _widget;
    private readonly string _runningText; // what the running one says: "Spinning", "Playing"...

    [ObservableProperty] private bool _isEmpty;



    // public



    public ObservableCollection<QueueRowViewModel> Rows { get; }



    // constructor



    public WidgetQueueListViewModel(QueueWidget widget, string runningText)
    {
        _widget = widget;
        _runningText = runningText;
        Rows = [];
        Sync();

        _widget.QueueChanged += Sync;
        _widget.PausedChanged += Sync;
    }



    // model events



    // the rows follow the queue (each run's row kept while it's there, so the list doesn't flicker)
    private void Sync()
    {
        var runs = _widget.Runs;
        foreach (var gone in Rows.Where(r => !runs.Contains(r.Run)).ToList()) Rows.Remove(gone);

        for (var i = 0; i < runs.Count; i++)
        {
            var at = Rows.ToList().FindIndex(r => r.Run == runs[i]);
            if (at < 0) Rows.Insert(i, new QueueRowViewModel(_widget, runs[i]));
            else if (at != i) Rows.Move(at, i);
            Rows[i].State = !runs[i].IsRunning ? "Waiting" : runs[i].IsPaused ? "Paused" : _runningText;
        }
        IsEmpty = Rows.Count == 0;
    }



    // disposal



    public override void Dispose()
    {
        _widget.QueueChanged -= Sync;
        _widget.PausedChanged -= Sync;
    }
}



// one row: its label, what it's doing, and its remove button
public sealed partial class QueueRowViewModel(QueueWidget widget, WidgetRun run) : ViewModelBase
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsWaiting))] private string _state = "";

    public WidgetRun Run => run;
    public string Label => run.Label;
    public bool IsWaiting => !run.IsRunning || run.IsPaused; // muted



    [RelayCommand] private void OnRemovePressed() => widget.TryRemove(run);



    public override void Dispose() { }
}
