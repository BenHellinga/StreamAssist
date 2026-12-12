using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Widgets.Model;



// what an alert changes on its widget before it's queued (null: as it is): these become the box's settings
public sealed record AlertChanges(
    string? File = null, string? Text = null, string? Sound = null, double? Seconds = null, bool? StretchToVideo = null,
    double? FadeInSeconds = null, double? FadeOutSeconds = null, double? MediaWidth = null, double? FontSize = null,
    string? TextColor = null, double? Volume = null, string? OutputDevice = null);



// one queued alert: the widget's settings as they were when it was queued. Length is how long it shows (its Seconds,
// or its video's length when it stretches to it, worked out by the WidgetManager when its turn comes); it starts showing
// LeadSeconds into its run's clock (the page loads its video meanwhile, so picture and sound start together)
public sealed class AlertRun(string label, AlertChanges settings) : WidgetRun(label)
{
    public string File { get; } = settings.File ?? "";
    public string Text { get; } = settings.Text ?? "";
    public string Sound { get; } = settings.Sound ?? "";
    public double Seconds { get; } = settings.Seconds ?? AlertWidget.DefaultSeconds;
    public bool StretchToVideo { get; } = settings.StretchToVideo ?? false;
    public double FadeInSeconds { get; } = settings.FadeInSeconds ?? 0;
    public double FadeOutSeconds { get; } = settings.FadeOutSeconds ?? 0;
    public double MediaWidth { get; } = settings.MediaWidth ?? 100;
    public double FontSize { get; } = settings.FontSize ?? AlertWidget.DefaultFontSize;
    public string TextColor { get; } = settings.TextColor ?? "#FFFFFF";
    public double Volume { get; } = settings.Volume ?? 1;
    public string OutputDevice { get; } = settings.OutputDevice ?? "Default";
    public bool IsVideo => AlertWidget.IsVideoPath(File);

    // set when its turn comes (the WidgetManager)
    public double Length { get; internal set; }
    public double Position => Elapsed.TotalSeconds - AlertWidget.LeadSeconds; // how far into its Length (below 0: still to show)

    // its fades, shortened together when they'd be longer than it is
    public (double In, double Out) Fades()
    {
        var total = FadeInSeconds + FadeOutSeconds;
        return total <= Length || total <= 0 ? (FadeInSeconds, FadeOutSeconds) : (FadeInSeconds * Length / total, FadeOutSeconds * Length / total);
    }

    // how faded in it is that far into its Length (0 before and after)
    public double AlphaAt(double seconds)
    {
        if (seconds < 0 || seconds >= Length) return 0;
        var (fadeIn, fadeOut) = Fades();
        var rising = fadeIn > 0 ? Math.Min(1, seconds / fadeIn) : 1;
        var falling = fadeOut > 0 ? Math.Min(1, (Length - seconds) / fadeOut) : 1;
        return Math.Min(rising, falling);
    }
}



// an alert on stream: an image, gif or video as wide as the widget (or a share of it), with text under it (centred,
// wrapping over as many lines as it needs), fading in and out, for its time or as long as its video. Its sound (the
// video's own, or its Sound file instead) is played by the app, fading with the picture. Alerts are queued (a script,
// or its box's Add to Queue) and show in turn; each takes the settings it was queued with (a script's become the
// widget's own). Its settings are saved; the queue only lives while the app runs. The WidgetManager times the one
// showing (its sound, then Finish), its pages draw it
public sealed class AlertWidget : QueueWidget
{
    // constants



    public const double DefaultSeconds = 5;
    public const double DefaultFontSize = 48;
    public const double MaxSeconds = 600;
    public const double MaxFadeSeconds = 60;
    public const double MaxFontSize = 500;
    public const double LeadSeconds = 0.4; // between its turn coming and it showing: the page loads its video meanwhile
    private static readonly string[] VideoExtensions = [".mp4", ".webm", ".mov", ".m4v", ".ogv"];



    // private



    private string _file;
    private string _text;
    private string _sound;
    private double _seconds;
    private bool _stretchToVideo;
    private double _fadeInSeconds;
    private double _fadeOutSeconds;
    private double _mediaWidth; // % of the widget's width
    private double _fontSize;
    private string _textColor;
    private double _volume;
    private string _outputDevice;



    // public



    [JsonIgnore] public override WidgetKind Kind => WidgetKind.Alert;
    [JsonIgnore] protected override (double Width, double Height, bool FillsCanvas) NewBox => (800, 600, false);
    [JsonIgnore] public string File => _file; // inside Assets/, empty: none
    [JsonIgnore] public string Text => _text;
    [JsonIgnore] public string Sound => _sound; // empty: the video's own sound
    [JsonIgnore] public double Seconds => _seconds;
    [JsonIgnore] public bool StretchToVideo => _stretchToVideo;
    [JsonIgnore] public double FadeInSeconds => _fadeInSeconds;
    [JsonIgnore] public double FadeOutSeconds => _fadeOutSeconds;
    [JsonIgnore] public double MediaWidth => _mediaWidth;
    [JsonIgnore] public double FontSize => _fontSize;
    [JsonIgnore] public string TextColor => _textColor;
    [JsonIgnore] public double Volume => _volume;
    [JsonIgnore] public string OutputDevice => _outputDevice;
    [JsonIgnore] public AlertRun? Showing => Current as AlertRun;



    // json



    [JsonInclude] [JsonPropertyName("file")]
    private string JsonFile
    {
        get => _file;
        set => _file = value ?? "";
    }

    [JsonInclude] [JsonPropertyName("text")]
    private string JsonText
    {
        get => _text;
        set => _text = value ?? "";
    }

    [JsonInclude] [JsonPropertyName("sound")]
    private string JsonSound
    {
        get => _sound;
        set => _sound = value ?? "";
    }

    [JsonInclude] [JsonPropertyName("seconds")]
    private double JsonSeconds
    {
        get => _seconds;
        set => _seconds = value is > 0 and <= MaxSeconds ? value : DefaultSeconds;
    }

    [JsonInclude] [JsonPropertyName("stretchToVideo")]
    private bool JsonStretchToVideo
    {
        get => _stretchToVideo;
        set => _stretchToVideo = value;
    }

    [JsonInclude] [JsonPropertyName("fadeInSeconds")]
    private double JsonFadeInSeconds
    {
        get => _fadeInSeconds;
        set => _fadeInSeconds = value is >= 0 and <= MaxFadeSeconds ? value : 0.5;
    }

    [JsonInclude] [JsonPropertyName("fadeOutSeconds")]
    private double JsonFadeOutSeconds
    {
        get => _fadeOutSeconds;
        set => _fadeOutSeconds = value is >= 0 and <= MaxFadeSeconds ? value : 0.5;
    }

    [JsonInclude] [JsonPropertyName("mediaWidth")]
    private double JsonMediaWidth
    {
        get => _mediaWidth;
        set => _mediaWidth = value is >= 5 and <= 100 ? value : 100;
    }

    [JsonInclude] [JsonPropertyName("fontSize")]
    private double JsonFontSize
    {
        get => _fontSize;
        set => _fontSize = value is >= 1 and <= MaxFontSize ? value : DefaultFontSize;
    }

    [JsonInclude] [JsonPropertyName("textColor")]
    private string JsonTextColor
    {
        get => _textColor;
        set => _textColor = WidgetOptionList.ParseColor(value ?? "") ?? "#FFFFFF";
    }

    [JsonInclude] [JsonPropertyName("volume")]
    private double JsonVolume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0, 1);
    }

    [JsonInclude] [JsonPropertyName("outputDevice")]
    private string JsonOutputDevice
    {
        get => _outputDevice;
        set => _outputDevice = value ?? "Default";
    }



    // constructor



    public AlertWidget()
    {
        _file = "";
        _text = "";
        _sound = "";
        _seconds = DefaultSeconds;
        _stretchToVideo = false;
        _fadeInSeconds = 0.5;
        _fadeOutSeconds = 0.5;
        _mediaWidth = 100;
        _fontSize = DefaultFontSize;
        _textColor = "#FFFFFF";
        _volume = 1;
        _outputDevice = "Default";
    }



    // public api: settings (each logs why it's refused; a script's alert checks them all first with Check)



    public bool TryApply(AlertChanges changes)
    {
        if (Check(changes) is { Length: > 0 } error)
        {
            AppLog.WriteError($"can't set alert '{Name}', {error}");
            return false;
        }

        Apply(changes);
        return true;
    }



    // what's wrong with an alert's settings ("" if nothing)
    public static string Check(AlertChanges changes)
    {
        if (changes.Seconds is { } seconds && !(seconds > 0 && seconds <= MaxSeconds)) return $"time {Format(seconds)} isn't above 0 and up to {MaxSeconds} seconds";
        if (changes.FadeInSeconds is { } fadeIn && !(fadeIn >= 0 && fadeIn <= MaxFadeSeconds)) return $"fade in {Format(fadeIn)} isn't 0 to {MaxFadeSeconds} seconds";
        if (changes.FadeOutSeconds is { } fadeOut && !(fadeOut >= 0 && fadeOut <= MaxFadeSeconds)) return $"fade out {Format(fadeOut)} isn't 0 to {MaxFadeSeconds} seconds";
        if (changes.MediaWidth is { } width && !(width >= 5 && width <= 100)) return $"media width {Format(width)} isn't 5 to 100 %";
        if (changes.FontSize is { } size && !(size >= 1 && size <= MaxFontSize)) return $"font size {Format(size)} isn't 1 to {MaxFontSize}";
        if (changes.TextColor is { } color && WidgetOptionList.ParseColor(color) == null) return $"'{color}' isn't a colour like #FFFFFF";
        if (changes.Volume is { } volume && !(volume is >= 0 and <= 1)) return $"volume {Format(volume)} isn't 0 to 1";
        return "";
    }



    // public api: alerts



    // queues an alert, its changes (checked first, all or nothing) made the widget's own. Null with an error for a bad
    // change; null and no error (quietly nothing) while it's off
    public AlertRun? TryQueueAlert(AlertChanges? changes, string label, out string error, Action? whenStarts = null, Action<RunOutcome>? whenEnds = null)
    {
        error = "";
        if (IsDisabled) return null;

        if (changes != null)
        {
            error = Check(changes);
            if (error != "") return null;
            Apply(changes);
        }

        var run = new AlertRun(label, Settings()) { WhenStarts = whenStarts, WhenEnds = whenEnds };
        return TryQueue(run) ? run : null;
    }



    // the widget's settings as a run takes them
    public AlertChanges Settings() => new(_file, _text, _sound, _seconds, _stretchToVideo, _fadeInSeconds, _fadeOutSeconds,
        _mediaWidth, _fontSize, _textColor, _volume, _outputDevice);



    // its turn: shows for its Seconds until the WidgetManager says otherwise (a stretched one's video length)
    protected override void OnRunStarting(WidgetRun run)
    {
        if (run is AlertRun alert) alert.Length = alert.Seconds;
    }



    // how long the running alert shows (the WidgetManager, once it has read its video's length), redrawn
    public void SetLength(AlertRun run, double seconds)
    {
        if (run != Current || !(seconds > 0)) return;
        run.Length = seconds;
        RaiseDrawChanged();
    }



    // helpers



    public static bool IsVideoPath(string path) => VideoExtensions.Any(e => path.Trim().EndsWith(e, StringComparison.OrdinalIgnoreCase));



    private void Apply(AlertChanges changes)
    {
        var changed = false;
        void Set<T>(ref T field, T? value) where T : notnull
        {
            if (value is null || value.Equals(field)) return;
            field = value;
            changed = true;
        }

        Set(ref _file, changes.File?.Trim());
        Set(ref _text, changes.Text);
        Set(ref _sound, changes.Sound?.Trim());
        if (changes.Seconds is { } seconds) Set(ref _seconds, seconds);
        if (changes.StretchToVideo is { } stretch) Set(ref _stretchToVideo, stretch);
        if (changes.FadeInSeconds is { } fadeIn) Set(ref _fadeInSeconds, fadeIn);
        if (changes.FadeOutSeconds is { } fadeOut) Set(ref _fadeOutSeconds, fadeOut);
        if (changes.MediaWidth is { } width) Set(ref _mediaWidth, width);
        if (changes.FontSize is { } size) Set(ref _fontSize, size);
        Set(ref _textColor, changes.TextColor is { } color ? WidgetOptionList.ParseColor(color) : null);
        if (changes.Volume is { } volume) Set(ref _volume, volume);
        Set(ref _outputDevice, changes.OutputDevice is { } device ? (device.Trim() == "" ? "Default" : device.Trim()) : null);
        if (changed) RaiseSettingsChanged();
    }



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
