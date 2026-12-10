using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Audio.Background;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



// a Dice box's settings (the board's size: the OBS source's; a roll's: the dice as notation, roll and show times, die
// size, colours, whether the total shows, sounds, their volumes and the output device), its queue of rolls and its
// preview: the dice resting in a row, tumbling while a roll runs, then their numbers. Typed values apply when their box
// is left, a refused one is put back
public sealed partial class DiceBodyViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly DiceWidget _dice;
    private readonly DispatcherTimer _redraw; // only while a roll runs

    [ObservableProperty] private string _boardWidthInput;
    [ObservableProperty] private string _boardHeightInput;
    [ObservableProperty] private string _diceInput;
    [ObservableProperty] private string _rollSecondsInput;
    [ObservableProperty] private string _showSecondsInput;
    [ObservableProperty] private string _dieSizeInput;
    [ObservableProperty] private string _colorInput;
    [ObservableProperty] private string _numberColorInput;
    [ObservableProperty] private bool _showTotal;
    [ObservableProperty] private string _hitSoundInput;
    [ObservableProperty] private string _landSoundInput;
    [ObservableProperty] private string _hitVolumeInput;
    [ObservableProperty] private string _landVolumeInput;
    [ObservableProperty] private string? _selectedOutputDevice;
    [ObservableProperty] private DiceFrame _previewFrame;



    // public



    public WidgetQueueViewModel Queue { get; }
    public IReadOnlyList<string> OutputDevices { get; }



    // constructor



    public DiceBodyViewModel(DiceWidget dice)
    {
        _dice = dice;
        _redraw = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        Queue = new(dice, "Rolling", _ => AddToQueue());
        OutputDevices = [AudioHelper.DefaultDevice, .. AudioHelper.GetDeviceNames()];

        _boardWidthInput = "";
        _boardHeightInput = "";
        _diceInput = "";
        _rollSecondsInput = "";
        _showSecondsInput = "";
        _dieSizeInput = "";
        _colorInput = "";
        _numberColorInput = "";
        _hitSoundInput = "";
        _landSoundInput = "";
        _hitVolumeInput = "";
        _landVolumeInput = "";
        _previewFrame = _dice.Frame();
        ShowSettings();

        _redraw.Tick += OnRedraw;
        _dice.SettingsChanged += OnDiceSettingsChanged;
        _dice.QueueChanged += OnDiceQueueChanged;
        if (_dice.IsRunning) _redraw.Start();
    }



    // ui events



    // each box on its own, so one refused value doesn't undo the others
    public void Commit()
    {
        if (!int.TryParse(BoardWidthInput.Trim(), out var width) || !_dice.TryApply(new DiceChanges(BoardWidth: width))) BoardWidthInput = Whole(_dice.BoardWidth);
        if (!int.TryParse(BoardHeightInput.Trim(), out var height) || !_dice.TryApply(new DiceChanges(BoardHeight: height))) BoardHeightInput = Whole(_dice.BoardHeight);
        if (!_dice.TrySetDiceText(DiceInput)) DiceInput = _dice.DiceText;
        if (!TryParse(RollSecondsInput, out var roll) || !_dice.TryApply(new DiceChanges(RollSeconds: roll))) RollSecondsInput = Format(_dice.RollSeconds);
        if (!TryParse(ShowSecondsInput, out var show) || !_dice.TryApply(new DiceChanges(ShowSeconds: show))) ShowSecondsInput = Format(_dice.ShowSeconds);
        if (!TryParse(DieSizeInput, out var size) || !_dice.TryApply(new DiceChanges(DieSize: size))) DieSizeInput = Format(_dice.DieSize);
        if (!_dice.TryApply(new DiceChanges(Color: ColorInput))) ColorInput = _dice.Color;
        if (!_dice.TryApply(new DiceChanges(NumberColor: NumberColorInput))) NumberColorInput = _dice.NumberColor;
        if (!TryParse(HitVolumeInput, out var hit) || !_dice.TryApply(new DiceChanges(HitVolume: hit))) HitVolumeInput = Format(_dice.HitVolume);
        if (!TryParse(LandVolumeInput, out var land) || !_dice.TryApply(new DiceChanges(LandVolume: land))) LandVolumeInput = Format(_dice.LandVolume);
        _dice.TryApply(new DiceChanges(HitSound: HitSoundInput, LandSound: LandSoundInput));
        ShowSettings();
    }



    partial void OnShowTotalChanged(bool value) => _dice.TryApply(new DiceChanges(ShowTotal: value));



    partial void OnSelectedOutputDeviceChanged(string? value)
    {
        if (value != null) _dice.TryApply(new DiceChanges(OutputDevice: value));
    }



    // Add to Queue: a roll with what the box has now (a box still being typed in counts)
    private void AddToQueue()
    {
        Commit();
        if (_dice.TryQueueRoll(null, "Manual", out var error) == null && error != "") AppLog.WriteError($"can't roll, {error}");
    }



    [RelayCommand] private Task OnBrowseHitPressed() => BrowseAsync("Hit Sound", path => _dice.TryApply(new DiceChanges(HitSound: path)));
    [RelayCommand] private Task OnBrowseLandPressed() => BrowseAsync("Land Sound", path => _dice.TryApply(new DiceChanges(LandSound: path)));



    // model events



    private void OnDiceSettingsChanged()
    {
        ShowSettings();
        PreviewFrame = _dice.Frame();
    }



    // a roll started or ended: moving while one runs
    private void OnDiceQueueChanged()
    {
        if (_dice.IsRunning) _redraw.Start();
        else _redraw.Stop();
        PreviewFrame = _dice.Frame();
    }



    private void OnRedraw(object? sender, EventArgs e) => PreviewFrame = _dice.Frame();



    // helpers



    private void ShowSettings()
    {
        BoardWidthInput = Whole(_dice.BoardWidth);
        BoardHeightInput = Whole(_dice.BoardHeight);
        DiceInput = _dice.DiceText;
        RollSecondsInput = Format(_dice.RollSeconds);
        ShowSecondsInput = Format(_dice.ShowSeconds);
        DieSizeInput = Format(_dice.DieSize);
        ColorInput = _dice.Color;
        NumberColorInput = _dice.NumberColor;
        ShowTotal = _dice.ShowTotal;
        HitSoundInput = _dice.HitSound;
        LandSoundInput = _dice.LandSound;
        HitVolumeInput = Format(_dice.HitVolume);
        LandVolumeInput = Format(_dice.LandVolume);
        SelectedOutputDevice = OutputDevices.Contains(_dice.OutputDevice) ? _dice.OutputDevice : AudioHelper.DefaultDevice;
    }



    private async Task BrowseAsync(string what, Action<string> set)
    {
        var (path, error) = await AssetPicker.PickAsync($"Select {what} (inside assets)");
        if (error != "") AppLog.WriteError(error);
        if (path != null) set(path);
    }



    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);



    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);



    // disposal



    public override void Dispose()
    {
        _redraw.Stop();
        _redraw.Tick -= OnRedraw;
        _dice.SettingsChanged -= OnDiceSettingsChanged;
        _dice.QueueChanged -= OnDiceQueueChanged;
        Queue.Dispose();
    }
}
