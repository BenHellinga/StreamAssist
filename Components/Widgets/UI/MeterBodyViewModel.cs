using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Audio.Background;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Widgets.UI;



// what a Meter's preview on its canvas draws: the gauge filled to its level
public sealed record MeterPreviewFrame(int Level, int Steps, string Title, string TitleFont, string Color);



// what its Alarm region's preview draws: its text (faint until the meter is full) between where the sirens stand
public sealed record MeterAlarmPreviewFrame(string AlertText, string Color, bool IsGoingOff);



// the Alarm region's preview on the stage (its own template there, the meter's body has the Meter region's)
public sealed partial class MeterAlarmStageViewModel : ViewModelBase
{
    [ObservableProperty] private MeterAlarmPreviewFrame? _preview;

    public override void Dispose() { } // nothing listened to: its meter's body sets it
}



// a Meter box's level with －/＋ to lower and raise it, and its settings (under Settings ▸: the gauge's title, steps and
// look, then its alarm's text, siren, sound), and what its two regions' previews draw. Typed values apply when their
// box is left, a refused one is put back
public sealed partial class MeterBodyViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly MeterWidget _meter;

    [ObservableProperty] private string _titleInput;
    [ObservableProperty] private string _stepsInput;
    [ObservableProperty] private string _titleFontInput;
    [ObservableProperty] private string _colorInput;
    [ObservableProperty] private string _alertTextInput;
    [ObservableProperty] private string _sirenImageInput;
    [ObservableProperty] private string _alarmSoundInput;
    [ObservableProperty] private string _alarmVolumeInput;
    [ObservableProperty] private string? _selectedOutputDevice;
    [ObservableProperty] private string _levelText;
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private MeterPreviewFrame? _preview;



    // public



    public IReadOnlyList<string> OutputDevices { get; }
    public MeterAlarmStageViewModel AlarmStage { get; }



    // constructor



    public MeterBodyViewModel(MeterWidget meter)
    {
        _meter = meter;
        OutputDevices = [AudioHelper.DefaultDevice, .. AudioHelper.GetDeviceNames()];
        AlarmStage = new();

        _titleInput = "";
        _stepsInput = "";
        _titleFontInput = "";
        _colorInput = "";
        _alertTextInput = "";
        _sirenImageInput = "";
        _alarmSoundInput = "";
        _alarmVolumeInput = "";
        _levelText = "";
        ShowSettings();

        _meter.SettingsChanged += OnMeterSettingsChanged;
        _meter.NameChanged += OnMeterSettingsChanged; // an empty title shows its name
        _meter.IsDisabledChanged += OnMeterIsDisabledChanged; // off, its alarm doesn't go off
    }



    // ui events



    public void Commit()
    {
        _meter.SetTitle(TitleInput);
        _meter.SetTitleFont(TitleFontInput);
        if (int.TryParse(StepsInput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var steps)) _meter.TrySetSteps(steps);
        _meter.TrySetColor(ColorInput);
        _meter.SetAlertText(AlertTextInput);
        _meter.SetSirenImage(SirenImageInput);
        _meter.SetAlarmSound(AlarmSoundInput);
        if (double.TryParse(AlarmVolumeInput.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var volume)) _meter.TrySetAlarmVolume(volume);
        ShowSettings(); // refused ones put back, typed ones tidied (e.g. a colour in capitals)
    }



    partial void OnSelectedOutputDeviceChanged(string? value)
    {
        if (value != null) _meter.SetOutputDevice(value);
    }



    [RelayCommand] private void OnLowerPressed() => _meter.ChangeLevel(-1);
    [RelayCommand] private void OnRaisePressed() => _meter.ChangeLevel(1);
    [RelayCommand] private void OnSettingsTogglePressed() => IsSettingsOpen = !IsSettingsOpen;
    [RelayCommand] private Task OnBrowseAlarmPressed() => BrowseAsync("Alarm Sound", _meter.SetAlarmSound);
    [RelayCommand] private Task OnBrowseSirenPressed() => BrowseAsync("Siren Image", _meter.SetSirenImage);



    // model events



    private void OnMeterSettingsChanged() => ShowSettings();
    private void OnMeterIsDisabledChanged(bool _) => ShowSettings();



    // helpers



    private void ShowSettings()
    {
        TitleInput = _meter.Title;
        StepsInput = _meter.Steps.ToString(CultureInfo.InvariantCulture);
        TitleFontInput = _meter.TitleFont;
        ColorInput = _meter.Color;
        AlertTextInput = _meter.AlertText;
        SirenImageInput = _meter.SirenImage;
        AlarmSoundInput = _meter.AlarmSound;
        AlarmVolumeInput = _meter.AlarmVolume.ToString("0.##", CultureInfo.InvariantCulture);
        SelectedOutputDevice = OutputDevices.Contains(_meter.OutputDevice) ? _meter.OutputDevice : AudioHelper.DefaultDevice;
        LevelText = $"{_meter.Level} / {_meter.Steps}";
        Preview = new(_meter.Level, _meter.Steps, _meter.ShownTitle, _meter.TitleFont, _meter.Color);
        AlarmStage.Preview = new(_meter.AlertText, _meter.Color, !_meter.IsDisabled && _meter.IsFull);
    }



    private static async Task BrowseAsync(string what, Action<string> set)
    {
        var (path, error) = await AssetPicker.PickAsync($"Select {what} (inside assets)");
        if (error != "") AppLog.WriteError(error);
        if (path != null) set(path);
    }



    // disposal



    public override void Dispose()
    {
        _meter.SettingsChanged -= OnMeterSettingsChanged;
        _meter.NameChanged -= OnMeterSettingsChanged;
        _meter.IsDisabledChanged -= OnMeterIsDisabledChanged;
    }
}
