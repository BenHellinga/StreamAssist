using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Components.Widgets.Model;



// a meter that fills up a step at a time (raised and lowered by scripts or its box's buttons), in two regions. The
// Meter: a glass tube with its title down its side, its fill easing to each level, sliding down out of its box while
// it's empty; full, it shakes and glows. The Alarm (usually filling the canvas, a 1920x1080 layout fitted to it): while
// it's full, its text flashing in the middle (half a second on, half off) between two siren lights (drawn ones with
// spinning beams, or its siren image), and its sound looping through the app (the built-in klaxon when there's no file)
// until it goes down. Its level is this session's only (empty at startup)
public sealed class MeterWidget : WidgetModel
{
    // constants



    public const int MaxSteps = 100;
    public const string DefaultFont = "Old English Text MT";



    // private



    private string _title;
    private int _steps;
    private string _titleFont;
    private string _color;
    private int _level; // this session's
    private string _alertText;
    private string _sirenImage;
    private string _alarmSound;
    private double _alarmVolume;
    private string _outputDevice;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.Meter;
    [JsonIgnore] public override IReadOnlyList<string> RegionNames => Regions;
    private static readonly string[] Regions = ["Meter", "Alarm"];
    public const int AlarmRegion = 1;
    protected override (double Width, double Height, bool FillsCanvas) NewBoxOf(int region) => region == AlarmRegion ? (1920, 1080, true) : (200, 480, false);
    [JsonIgnore] public string Title => _title; // down its side, empty: the widget's name
    [JsonIgnore] public string ShownTitle => _title == "" ? Name : _title;
    [JsonIgnore] public int Steps => _steps;
    [JsonIgnore] public string TitleFont => _titleFont; // a Windows font's name
    [JsonIgnore] public string Color => _color; // the fill, its title and its alarm's text
    [JsonIgnore] public int Level => _level;
    [JsonIgnore] public bool IsFull => _level >= _steps;
    [JsonIgnore] public string AlertText => _alertText; // flashes while it's full
    [JsonIgnore] public string SirenImage => _sirenImage; // inside Assets/ (a gif or animated png, its own light around it), empty: drawn ones
    [JsonIgnore] public string AlarmSound => _alarmSound; // inside Assets/, empty: the built-in klaxon
    [JsonIgnore] public double AlarmVolume => _alarmVolume;
    [JsonIgnore] public string OutputDevice => _outputDevice;



    // json



    [JsonInclude] [JsonPropertyName("title")]
    private string JsonTitle { get => _title; set => _title = value?.Trim() ?? ""; }

    [JsonInclude] [JsonPropertyName("steps")]
    private int JsonSteps { get => _steps; set => _steps = value is >= 1 and <= MaxSteps ? value : 5; }

    [JsonInclude] [JsonPropertyName("titleFont")]
    private string JsonTitleFont { get => _titleFont; set => _titleFont = string.IsNullOrWhiteSpace(value) ? DefaultFont : value.Trim(); }

    [JsonInclude] [JsonPropertyName("color")]
    private string JsonColor { get => _color; set => _color = WidgetOptionList.ParseColor(value ?? "") ?? "#E01B1B"; }

    [JsonInclude] [JsonPropertyName("alertText")]
    private string JsonAlertText { get => _alertText; set => _alertText = value?.Trim() ?? ""; }

    [JsonInclude] [JsonPropertyName("sirenImage")]
    private string JsonSirenImage { get => _sirenImage; set => _sirenImage = value?.Trim() ?? ""; }

    [JsonInclude] [JsonPropertyName("alarmSound")]
    private string JsonAlarmSound { get => _alarmSound; set => _alarmSound = value?.Trim() ?? ""; }

    [JsonInclude] [JsonPropertyName("alarmVolume")]
    private double JsonAlarmVolume { get => _alarmVolume; set => _alarmVolume = value is >= 0 and <= 1 ? value : 0.5; }

    [JsonInclude] [JsonPropertyName("outputDevice")]
    private string JsonOutputDevice { get => _outputDevice; set => _outputDevice = string.IsNullOrWhiteSpace(value) ? "Default" : value.Trim(); }



    // constructor



    public MeterWidget()
    {
        _title = "";
        _steps = 5;
        _titleFont = DefaultFont;
        _color = "#E01B1B";
        _level = 0;
        _alertText = "MAXED OUT";
        _sirenImage = "";
        _alarmSound = "";
        _alarmVolume = 0.5;
        _outputDevice = "Default";
    }



    // public api: the level



    // a step count up (or down, negative), stopping at empty and full (going past them is no error: spamming it is
    // the point). Gives the level it's at now
    public int ChangeLevel(int by)
    {
        SetLevel((int)Math.Clamp((long)_level + by, 0, _steps));
        return _level;
    }



    public bool TrySetLevel(int level)
    {
        if (level < 0 || level > _steps)
        {
            AppLog.WriteError($"can't set meter '{Name}' to {level}, it's 0 to {_steps}");
            return false;
        }

        SetLevel(level);
        return true;
    }



    // public api: settings



    public void SetTitle(string title) => Set(ref _title, title.Trim());
    public void SetTitleFont(string font) => Set(ref _titleFont, font.Trim() == "" ? DefaultFont : font.Trim());
    public void SetAlertText(string text) => Set(ref _alertText, text.Trim());
    public void SetSirenImage(string path) => Set(ref _sirenImage, path.Trim());
    public void SetAlarmSound(string path) => Set(ref _alarmSound, path.Trim());
    public void SetOutputDevice(string device) => Set(ref _outputDevice, device.Trim() == "" ? "Default" : device.Trim());



    public bool TrySetAlarmVolume(double volume)
    {
        if (!(volume is >= 0 and <= 1))
        {
            AppLog.WriteError($"can't set meter alarm volume to {volume}, it's 0 to 1");
            return false;
        }

        if (volume == _alarmVolume) return true;
        _alarmVolume = volume;
        RaiseSettingsChanged();
        return true;
    }



    // fewer steps than its level brings the level down to full
    public bool TrySetSteps(int steps)
    {
        if (steps is < 1 or > MaxSteps)
        {
            AppLog.WriteError($"can't set meter steps to {steps}, it's 1 to {MaxSteps}");
            return false;
        }

        if (steps == _steps) return true;
        _steps = steps;
        _level = Math.Min(_level, steps);
        RaiseSettingsChanged();
        return true;
    }



    public bool TrySetColor(string color)
    {
        if (WidgetOptionList.ParseColor(color) is not { } parsed)
        {
            AppLog.WriteError($"can't set meter colour to '{color}', it isn't a colour like #FF8800");
            return false;
        }

        Set(ref _color, parsed);
        return true;
    }



    // helpers



    internal override void TakeSessionFrom(WidgetModel old)
    {
        if (old is MeterWidget meter) _level = Math.Min(meter._level, _steps);
    }



    // drawn again, not saved (the level is this session's)
    private void SetLevel(int level)
    {
        if (level == _level) return;

        _level = level;
        RaiseDrawChanged();
    }



    private void Set(ref string field, string value)
    {
        if (value == field) return;

        field = value;
        RaiseSettingsChanged();
    }
}
