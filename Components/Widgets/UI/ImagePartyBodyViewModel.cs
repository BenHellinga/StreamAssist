using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Core.Dragging;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Persistence;

namespace StreamAssist.Components.Widgets.UI;



// which widget binding is open in the Widgets tab's bottom editor (at most one; for now an image party's When Corner Hit)
public static class WidgetBindingSelection
{
    private static ImagePartyWidget? _selected;

    public static ImagePartyWidget? Selected => _selected;

    public static event Action? Changed;



    // clicking the open bind box again closes it
    public static void Toggle(ImagePartyWidget party) => Set(_selected == party ? null : party);



    public static void Set(ImagePartyWidget? party)
    {
        if (_selected == party) return;

        _selected = party;
        Changed?.Invoke();
    }
}



// an Image Party box's settings (canvas size, randomness, size and speed multipliers for every item), its When Corner
// Hit bind box, its Items heading (Clear, Add Item, Parameters: the add settings, a row each: file and Browse…, size,
// speed, how long, how many copies; the boxes keep what was typed, for another), its items (a row each: file, size, speed, time left, remove) and its preview: the canvas with
// everything bouncing (an image as it is, a gif's first frame). Typed values apply when their box is left, a refused one
// is put back
public sealed partial class ImagePartyBodyViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly ImagePartyWidget _party;
    private readonly Dictionary<string, Bitmap?> _bitmaps; // the preview's images by path, loaded once

    [ObservableProperty] private string _canvasWidthInput;
    [ObservableProperty] private string _canvasHeightInput;
    [ObservableProperty] private string _speedMultiplierInput;
    [ObservableProperty] private string _randomnessInput;
    [ObservableProperty] private string _sizeMultiplierInput;
    [ObservableProperty] private string _newFileInput;
    [ObservableProperty] private string _newSizeInput;
    [ObservableProperty] private string _newSpeedInput;
    [ObservableProperty] private string _newSecondsInput; // empty: until it's removed
    [ObservableProperty] private string _newCountInput;
    [ObservableProperty] private bool _isEmpty; // clear dimmed
    [ObservableProperty] private bool _isParametersOpen; // the add settings show
    [ObservableProperty] private PartyPreviewFrame _previewFrame;



    // public



    public ObservableCollection<PartyItemRowViewModel> Rows { get; }
    public CornerBindBoxViewModel CornerBindBox { get; }



    // constructor



    public ImagePartyBodyViewModel(ImagePartyWidget party)
    {
        _party = party;
        _bitmaps = [];
        Rows = [];
        CornerBindBox = new(party);

        _canvasWidthInput = "";
        _canvasHeightInput = "";
        _speedMultiplierInput = "";
        _randomnessInput = "";
        _sizeMultiplierInput = "";
        _newFileInput = "";
        _newSizeInput = Format(ImagePartyWidget.DefaultSize);
        _newSpeedInput = Format(ImagePartyWidget.DefaultSpeed);
        _newSecondsInput = "";
        _newCountInput = "1";
        _previewFrame = Frame();
        ShowSettings();
        SyncRows();

        _party.SettingsChanged += OnPartySettingsChanged;
        _party.ItemsChanged += SyncRows;
        _party.LiveChanged += OnPartyLiveChanged;
    }



    // ui events



    public void Commit()
    {
        if (!int.TryParse(CanvasWidthInput.Trim(), out var width) || !int.TryParse(CanvasHeightInput.Trim(), out var height) || !_party.TrySetCanvas(width, height))
        {
            CanvasWidthInput = _party.CanvasWidth.ToString(CultureInfo.InvariantCulture);
            CanvasHeightInput = _party.CanvasHeight.ToString(CultureInfo.InvariantCulture);
        }
        if (!TryParse(SpeedMultiplierInput, out var speed) || !_party.TrySetSpeedMultiplier(speed)) SpeedMultiplierInput = Format(_party.SpeedMultiplier);
        if (!TryParse(RandomnessInput, out var randomness) || !_party.TrySetRandomness(randomness)) RandomnessInput = Format(_party.Randomness);
        if (!TryParse(SizeMultiplierInput, out var multiplier) || !_party.TrySetSizeMultiplier(multiplier)) SizeMultiplierInput = Format(_party.SizeMultiplier);
    }



    // the add row: that many copies of the file, each the size and speed typed, for the time typed (empty: until removed)
    [RelayCommand]
    private void OnAddPressed()
    {
        if (!TryRead(NewSizeInput, "size", out var size) || !TryRead(NewSpeedInput, "speed", out var speed) || !TryRead(NewSecondsInput, "time", out var seconds)) return;
        if (!int.TryParse(NewCountInput.Trim(), out var count) || count < 1)
        {
            AppLog.WriteError($"can't add to image party '{_party.Name}', '{NewCountInput.Trim()}' copies isn't a whole number from 1");
            return;
        }

        if (!System.IO.File.Exists(AppPaths.TryResolveAsset(NewFileInput, out var full, out _) ? full : ""))
        {
            AppLog.WriteError($"can't add to image party '{_party.Name}', no file '{NewFileInput.Trim()}' in assets");
            return;
        }
        _party.TryAddItems(NewFileInput, Enumerable.Repeat((seconds, size, speed), count).ToList());
    }



    [RelayCommand]
    private async Task OnBrowseNewPressed()
    {
        var (path, error) = await AssetPicker.PickAsync("Select an image or gif (inside assets)");
        if (error != "") AppLog.WriteError(error);
        if (path != null) NewFileInput = path;
    }



    [RelayCommand] private void OnClearPressed() => _party.ClearItems();



    [RelayCommand] private void OnParametersTogglePressed() => IsParametersOpen = !IsParametersOpen;



    // model events



    private void OnPartySettingsChanged()
    {
        ShowSettings();
        PreviewFrame = Frame();
    }



    private void OnPartyLiveChanged()
    {
        PreviewFrame = Frame();
        foreach (var row in Rows) row.ShowLeft();
    }



    // helpers



    private void ShowSettings()
    {
        CanvasWidthInput = _party.CanvasWidth.ToString(CultureInfo.InvariantCulture);
        CanvasHeightInput = _party.CanvasHeight.ToString(CultureInfo.InvariantCulture);
        SpeedMultiplierInput = Format(_party.SpeedMultiplier);
        RandomnessInput = Format(_party.Randomness);
        SizeMultiplierInput = Format(_party.SizeMultiplier);
    }



    private PartyPreviewFrame Frame()
    {
        var items = _party.Frame();
        foreach (var item in items.Where(i => !_bitmaps.ContainsKey(i.Path))) _bitmaps[item.Path] = Load(item.Path);
        return new(_party.CanvasWidth, _party.CanvasHeight, items, _bitmaps);
    }



    // an image (a gif's first frame) for the preview, null if it can't be read
    private static Bitmap? Load(string path)
    {
        try
        {
            return AppPaths.TryResolveAsset(path, out var full, out _) && System.IO.File.Exists(full) ? new Bitmap(full) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }



    // the rows follow the items, keeping the view model of each one that's still there (so the box being typed in
    // stays the same box)
    private void SyncRows()
    {
        var items = _party.Items;
        foreach (var gone in Rows.Where(r => !items.Contains(r.Item)).ToList())
        {
            Rows.Remove(gone);
            gone.Dispose();
        }

        for (var i = 0; i < items.Count; i++)
        {
            var at = Rows.ToList().FindIndex(r => r.Item == items[i]);
            if (at == i) continue;
            if (at >= 0) Rows.Move(at, i);
            else Rows.Insert(i, new PartyItemRowViewModel(_party, items[i]));
        }
        IsEmpty = Rows.Count == 0;
        PreviewFrame = Frame();
    }



    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);



    // an add row's box: empty is null (the default; for the time, until it's removed), anything else must be a number
    private bool TryRead(string text, string what, out double? value)
    {
        value = null;
        if (text.Trim() == "") return true;
        if (TryParse(text, out var number))
        {
            value = number;
            return true;
        }

        AppLog.WriteError($"can't add to image party '{_party.Name}', {what} '{text.Trim()}' isn't a number");
        return false;
    }



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);



    // disposal



    public override void Dispose()
    {
        _party.SettingsChanged -= OnPartySettingsChanged;
        _party.ItemsChanged -= SyncRows;
        _party.LiveChanged -= OnPartyLiveChanged;
        foreach (var row in Rows) row.Dispose();
        CornerBindBox.Dispose();
        foreach (var bitmap in _bitmaps.Values) bitmap?.Dispose();
    }
}



// what the preview draws: the canvas size, the items where they are, and the images it has for them
public sealed record PartyPreviewFrame(int CanvasWidth, int CanvasHeight, IReadOnlyList<PartyItemState> Items, IReadOnlyDictionary<string, Bitmap?> Images);



// one item's row: its file, its size and speed (typed, applied when the box is left), the time it has left, and remove
public sealed partial class PartyItemRowViewModel : ViewModelBase, ICommitOnLeave
{
    // private



    private readonly ImagePartyWidget _party;
    private readonly PartyItem _item;

    [ObservableProperty] private string _sizeInput;
    [ObservableProperty] private string _speedInput;
    [ObservableProperty] private string _left;



    // public



    public PartyItem Item => _item;
    public string Name => System.IO.Path.GetFileName(_item.Path);



    // constructor



    public PartyItemRowViewModel(ImagePartyWidget party, PartyItem item)
    {
        _party = party;
        _item = item;
        _sizeInput = "";
        _speedInput = "";
        _left = "";
        Show();
        ShowLeft();

        _item.Changed += Show;
    }



    // ui events



    public void Commit()
    {
        if (!double.TryParse(SizeInput.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || !_party.TrySetItemSize(_item, size))
            SizeInput = Format(_item.Size);
        if (!double.TryParse(SpeedInput.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) || !_party.TrySetItemSpeed(_item, speed))
            SpeedInput = Format(_item.Speed);
    }



    [RelayCommand] private void OnRemovePressed() => _party.RemoveItem(_item);



    // the time it has left, to the second ("Stays" until it's removed)
    public void ShowLeft() => Left = _item.SecondsLeft(_party.Time) is { } seconds
        ? TimeSpan.FromSeconds(Math.Ceiling(seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture)
        : "Stays";



    // model events



    private void Show()
    {
        SizeInput = Format(_item.Size);
        SpeedInput = Format(_item.Speed);
    }



    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);



    // disposal



    public override void Dispose() => _item.Changed -= Show;
}



// the When Corner Hit bind box, like a dock button's: click to edit its binding below, drop a binding on it, edit
// buttons on hover, it flashes when it runs
public sealed partial class CornerBindBoxViewModel : ViewModelBase, IDroppable, IEditButtons
{
    // private



    private readonly ImagePartyWidget _party;
    private BindableModel? _bindable;
    private readonly Flash _flash;

    [ObservableProperty] private bool _isBound;
    [ObservableProperty] private bool _isDisabled;
    [ObservableProperty] private bool _isTriggered;



    // public



    public bool CanCollapse => false;
    public bool IsCollapsed => false;
    public bool CanCopy => true;
    public bool CanToggle => true;
    [RelayCommand] private void OnCopyButtonPressed() { if (_bindable != null) BlockClipboard.CopyBindable(_bindable); }



    // constructor



    public CornerBindBoxViewModel(ImagePartyWidget party)
    {
        _party = party;
        _flash = new(isOn => IsTriggered = isOn);
        SetBindable(_party.CornerBindable);

        _party.CornerBindableChanged += OnCornerBindableChanged;
    }



    // ui events



    public void OnBindBoxClicked() => WidgetBindingSelection.Toggle(_party);



    [RelayCommand] private void OnToggleButtonPressed() => _bindable?.SetIsDisabled(!_bindable.IsDisabled);
    [RelayCommand] private void OnRemoveButtonPressed() => _party.UnbindCorner();
    [RelayCommand] private void OnCollapseButtonPressed() { }



    // drag drop: a whole binding (from a key or another bind box) while it has none



    public bool CanAcceptDropPayload(object payload) => payload is BindableDragPayload dragged && dragged.Bindable != _bindable && _party.CornerBindable == null;



    public bool PassesOn(object payload) => false;



    public void OnDroppedOn(object payload, object? zoneContext)
    {
        if (payload is not BindableDragPayload dragged) return;

        var copy = BindableModel.DeepCopy(dragged.Bindable);
        if (!_party.TryBindCorner(copy))
        {
            copy.Dispose();
            return;
        }
        dragged.RemoveFromSource?.Invoke(); // only once the copy is safely bound
    }



    public object? GetDragPayload() => _bindable == null ? null : new BindableDragPayload(_bindable, _party.UnbindCorner);



    // model events



    private void OnCornerBindableChanged() => SetBindable(_party.CornerBindable);
    private void OnBindableChanged() => IsBound = _bindable?.HasContent ?? false;
    private void OnBindableIsDisabledChanged(bool isDisabled) => IsDisabled = isDisabled;
    private void OnBindableTriggered() => _flash.Trigger();



    // helpers



    private void SetBindable(BindableModel? bindable)
    {
        if (_bindable != null)
        {
            _bindable.Changed -= OnBindableChanged;
            _bindable.IsDisabledChanged -= OnBindableIsDisabledChanged;
            _bindable.Triggered -= OnBindableTriggered;
        }

        _bindable = bindable;
        IsBound = _bindable?.HasContent ?? false;
        IsDisabled = _bindable?.IsDisabled ?? false;

        if (_bindable != null)
        {
            _bindable.Changed += OnBindableChanged;
            _bindable.IsDisabledChanged += OnBindableIsDisabledChanged;
            _bindable.Triggered += OnBindableTriggered;
        }
    }



    // disposal



    public override void Dispose()
    {
        _party.CornerBindableChanged -= OnCornerBindableChanged;
        SetBindable(null);
        _flash.Dispose();
    }
}
