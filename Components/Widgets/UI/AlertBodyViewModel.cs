using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Audio.Background;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Persistence;

namespace StreamAssist.Components.Widgets.UI;



// an Alert box's settings (its picture, text, sound, time or stretched to its video, fades, the picture's width, the
// text's size and colour, the volume and output device: what Play Alert and a script's alert use when it doesn't set
// them, and what a script's last alert set), its queue and its preview: the alert showing, fading as it does on stream,
// or the box's settings while none is (an image as it is, a gif's first frame, a video by its name). Typed values apply
// when their box is left, a refused one is put back
public sealed partial class AlertBodyViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly AlertWidget _alert;
    private readonly DispatcherTimer _redraw; // only while one shows
    private readonly Dictionary<string, Bitmap?> _bitmaps; // the preview's images by path, loaded once

    [ObservableProperty] private string _fileInput;
    [ObservableProperty] private string _textInput;
    [ObservableProperty] private string _soundInput;
    [ObservableProperty] private string _secondsInput;
    [ObservableProperty] private bool _stretchToVideo;
    [ObservableProperty] private string _fadeInInput;
    [ObservableProperty] private string _fadeOutInput;
    [ObservableProperty] private string _mediaWidthInput;
    [ObservableProperty] private string _fontSizeInput;
    [ObservableProperty] private string _textColorInput;
    [ObservableProperty] private string _volumeInput;
    [ObservableProperty] private string? _selectedOutputDevice;
    [ObservableProperty] private Bitmap? _previewImage;
    [ObservableProperty] private string _previewMediaName; // a video (or a file it can't show), by its name
    [ObservableProperty] private string _previewText;
    [ObservableProperty] private IBrush _previewTextBrush;
    [ObservableProperty] private double _previewOpacity;
    [ObservableProperty] private double _previewFontSize; // its text's size in canvas pixels, as the page draws it



    // public



    public WidgetQueueViewModel Queue { get; }
    public IReadOnlyList<string> OutputDevices { get; }



    // constructor



    public AlertBodyViewModel(AlertWidget alert)
    {
        _alert = alert;
        _redraw = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _bitmaps = [];
        Queue = new(alert, "Showing", _ => AddToQueue());
        OutputDevices = [AudioHelper.DefaultDevice, .. AudioHelper.GetDeviceNames()];

        _fileInput = "";
        _textInput = "";
        _soundInput = "";
        _secondsInput = "";
        _fadeInInput = "";
        _fadeOutInput = "";
        _mediaWidthInput = "";
        _fontSizeInput = "";
        _textColorInput = "";
        _volumeInput = "";
        _previewMediaName = "";
        _previewText = "";
        _previewTextBrush = Brushes.White;
        _previewOpacity = 1;
        ShowSettings();
        ShowPreview();

        _redraw.Tick += OnRedraw;
        _alert.SettingsChanged += OnAlertChanged;
        _alert.QueueChanged += OnAlertQueueChanged;
        if (_alert.IsRunning) _redraw.Start();
    }



    // ui events



    public void Commit()
    {
        _alert.TryApply(new(File: FileInput, Text: TextInput, Sound: SoundInput));
        if (!TryParse(SecondsInput, out var seconds) || !_alert.TryApply(new(Seconds: seconds))) SecondsInput = Format(_alert.Seconds);
        if (!TryParse(FadeInInput, out var fadeIn) || !_alert.TryApply(new(FadeInSeconds: fadeIn))) FadeInInput = Format(_alert.FadeInSeconds);
        if (!TryParse(FadeOutInput, out var fadeOut) || !_alert.TryApply(new(FadeOutSeconds: fadeOut))) FadeOutInput = Format(_alert.FadeOutSeconds);
        if (!TryParse(MediaWidthInput, out var width) || !_alert.TryApply(new(MediaWidth: width))) MediaWidthInput = Format(_alert.MediaWidth);
        if (!TryParse(FontSizeInput, out var size) || !_alert.TryApply(new(FontSize: size))) FontSizeInput = Format(_alert.FontSize);
        if (!_alert.TryApply(new(TextColor: TextColorInput))) TextColorInput = _alert.TextColor;
        if (!TryParse(VolumeInput, out var volume) || !_alert.TryApply(new(Volume: volume))) VolumeInput = Format(_alert.Volume);
        ShowSettings();
    }



    partial void OnStretchToVideoChanged(bool value) => _alert.TryApply(new(StretchToVideo: value));



    partial void OnSelectedOutputDeviceChanged(string? value)
    {
        if (value != null) _alert.TryApply(new(OutputDevice: value));
    }



    // Add to Queue: an alert with what the box has now (a box still being typed in counts)
    private void AddToQueue()
    {
        Commit();
        if (_alert.TryQueueAlert(null, "Manual", out var error) == null && error != "") AppLog.WriteError($"can't play alert, {error}");
    }



    [RelayCommand] private Task OnBrowseFilePressed() => BrowseAsync("an image, gif or video", path => _alert.TryApply(new(File: path)));
    [RelayCommand] private Task OnBrowseSoundPressed() => BrowseAsync("a sound", path => _alert.TryApply(new(Sound: path)));



    // model events



    private void OnAlertChanged()
    {
        ShowSettings();
        ShowPreview();
    }



    private void OnAlertQueueChanged()
    {
        if (_alert.IsRunning) _redraw.Start();
        else _redraw.Stop();
        ShowPreview();
    }



    private void OnRedraw(object? sender, EventArgs e) => ShowPreview();



    // helpers



    private void ShowSettings()
    {
        FileInput = _alert.File;
        TextInput = _alert.Text;
        SoundInput = _alert.Sound;
        SecondsInput = Format(_alert.Seconds);
        StretchToVideo = _alert.StretchToVideo;
        FadeInInput = Format(_alert.FadeInSeconds);
        FadeOutInput = Format(_alert.FadeOutSeconds);
        MediaWidthInput = Format(_alert.MediaWidth);
        FontSizeInput = Format(_alert.FontSize);
        TextColorInput = _alert.TextColor;
        VolumeInput = Format(_alert.Volume);
        SelectedOutputDevice = OutputDevices.Contains(_alert.OutputDevice) ? _alert.OutputDevice : AudioHelper.DefaultDevice;
    }



    // the alert showing as it fades, or the box's settings at full strength while none is
    private void ShowPreview()
    {
        var showing = _alert.Showing;
        var (file, text, color, size) = showing is { } run ? (run.File, run.Text, run.TextColor, run.FontSize) : (_alert.File, _alert.Text, _alert.TextColor, _alert.FontSize);

        PreviewImage = file == "" || AlertWidget.IsVideoPath(file) ? null : Image(file);
        PreviewMediaName = file != "" && PreviewImage == null ? System.IO.Path.GetFileName(file) : "";
        PreviewText = text;
        PreviewTextBrush = Color.TryParse(color, out var parsed) ? new SolidColorBrush(parsed) : Brushes.White;
        PreviewOpacity = showing is { } shown ? shown.AlphaAt(shown.Position) : 1;
        PreviewFontSize = size;
    }



    private Bitmap? Image(string path)
    {
        if (_bitmaps.TryGetValue(path, out var known)) return known;
        Bitmap? bitmap = null;
        try
        {
            if (AppPaths.TryResolveAsset(path, out var full, out _) && System.IO.File.Exists(full)) bitmap = new Bitmap(full);
        }
        catch (Exception)
        {
            // not an image it can read: shown by its name
        }
        _bitmaps[path] = bitmap;
        return bitmap;
    }



    private static async Task BrowseAsync(string what, Action<string> set)
    {
        var (path, error) = await AssetPicker.PickAsync($"Select {what} (inside assets)");
        if (error != "") AppLog.WriteError(error);
        if (path != null) set(path);
    }



    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);



    // disposal



    public override void Dispose()
    {
        _redraw.Stop();
        _redraw.Tick -= OnRedraw;
        _alert.SettingsChanged -= OnAlertChanged;
        _alert.QueueChanged -= OnAlertQueueChanged;
        Queue.Dispose();
        foreach (var bitmap in _bitmaps.Values) bitmap?.Dispose();
    }
}
