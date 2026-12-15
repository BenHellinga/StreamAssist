using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.CSharp.Background;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Utilities;
using StreamAssist.Shell;

namespace StreamAssist.Components.Blocks.UI;



// the bottom panel block editor: one bindable's block tree on the left, the block list on the right
// every tab that edits bindables uses this (the keyboard's KeybindViewModel builds on it, the chatbot uses it directly)
// something with no binding yet (an unbound key or bind box) gets a draft: an unsaved binding that's only saved
// (by the owner's save callback) on its first change, and thrown away if nothing was changed. Test runs the binding
// once with the values in the Parameters list (each listed parameter's, plus extra name / value rows); the values are
// remembered by name for the session, so switching bindings keeps what was typed. A binding can be switched to C#: its
// script (Config/Scripts/<id>.cs) runs instead of its blocks, edited in VS Code, and the panel shows whether it compiles
public partial class BindableEditorViewModel : ViewModelBase, ICommitOnLeave
{
    // shared by every editor while the app runs: Test's values by parameter name, and the extra rows



    private static readonly Dictionary<string, string> TestValues = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<(string Name, string Value)> ExtraTestValues = [];



    // private



    private readonly WindowLayoutModel _layout;
    private readonly BlockPaletteViewModel _palette;
    private BindableModel? _bindable; // what's being edited, a saved binding or a draft
    private readonly CallbackBlocker _labelBlocker; // stops the label box writing back a label it was just given
    private Func<BindableModel, bool>? _saveDraft; // set while it's a draft

    [ObservableProperty] private BlockSlotListViewModel? _rootSlot; // the root list, run top to bottom
    [ObservableProperty] private bool _hasBindable;
    [ObservableProperty] private string _bindLabel; // the label box above the blocks, typing in it sets the bindable's label
    [ObservableProperty] private bool _isBindDisabled; // colours the label red like the key / bind box
    [ObservableProperty] private bool _canEditBindLabel; // only a saved binding with blocks can be labelled (not a draft)
    [ObservableProperty] private string _label;
    [ObservableProperty] private string _emptyText; // shown when nothing is being edited, e.g. "No key selected"
    [ObservableProperty] private IReadOnlyList<ParameterInfo> _parameters; // what Get Parameter can read here
    [ObservableProperty] private bool _isParametersOpen; // the Parameters list is expanded (stays open between bindings)
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BlockListColumnWidth))] private GridLength _blockListWidth; // the block list's width, kept while it's hidden
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BlockListColumnWidth), nameof(BlockListMinWidth))]
    private bool _isCSharp; // the binding runs its C# script: the panel shows the script's controls, not blocks
    [ObservableProperty] private string _output; // the script's compiles, Prints and errors this session, e.g. "[14:02:11] compiled"
    [ObservableProperty] private string _loopLimitInput; // the script's limits in seconds, "Off" for none (applied on leave)
    [ObservableProperty] private string _runLimitInput;
    [ObservableProperty] private string _lockWaitInput;



    // public



    public BlockPaletteViewModel Palette => _palette;
    public BindableModel? Bindable => _bindable;
    public ObservableCollection<TestParameterViewModel> TestParameters { get; } // one per listed parameter
    public ObservableCollection<TestParameterViewModel> ExtraParameters { get; } // typed name / value rows, the last one empty



    // constructor



    public BindableEditorViewModel(WindowLayoutModel layout, string emptyText)
    {
        _layout = layout;
        _emptyText = emptyText;

        _palette = new(layout,
            BlockGroup.Control, BlockGroup.Logic, BlockGroup.Math, BlockGroup.Text, BlockGroup.Parameters, BlockGroup.Variables, BlockGroup.Tables, BlockGroup.App, BlockGroup.Dashboard, BlockGroup.Widgets,
            BlockGroup.Twitch, BlockGroup.Obs, BlockGroup.Voicemeeter, BlockGroup.Spotify);

        _labelBlocker = new();
        _bindLabel = "";
        _bindable = null;
        _saveDraft = null;
        _rootSlot = null;
        _hasBindable = false;
        _label = "";
        _parameters = [];
        _isParametersOpen = false;
        _isCSharp = false;
        _output = "";
        _loopLimitInput = "";
        _runLimitInput = "";
        _lockWaitInput = "";
        TestParameters = [];
        ExtraParameters = [];

        foreach (var (name, value) in ExtraTestValues) AddExtra(name, value);
        AddExtra("", "");
        _blockListWidth = new(_layout.GetPanelSize(WindowLayoutModel.BlockListPanel, 200));

        _layout.PanelSizeChanged += OnLayoutPanelSizeChanged;
        if (GlobalContext.ScriptManager is { } scripts) scripts.OutputChanged += OnScriptOutputChanged;
    }



    // keys and microphones are held (pressed, then let go), so their scripts also get OnReleasedAsync
    protected virtual bool IsHeldTrigger => false;



    // public api



    // starts editing a saved binding, label is the header text (e.g. which key or command it belongs to),
    // parameters are what its trigger passes (none for keys)
    public void ShowBindable(BindableModel bindable, string label, IReadOnlyList<ParameterInfo>? parameters = null) =>
        Show(bindable, label, parameters, saveDraft: null);



    // starts editing a fresh unsaved binding for something with no binding yet, its first change that leaves it
    // with a block calls saveDraft (e.g. bind it to the key), which returns false if it couldn't (it stays a draft)
    // it starts as C# with no script yet (Open in VS Code makes one, which saves it); Switch to Blocks shows an On
    // Pressed for keys (they have a press and a release), nothing for things that just fire once
    public void ShowDraft(string label, Func<BindableModel, bool> saveDraft, IReadOnlyList<ParameterInfo>? parameters = null, bool startWithOnPressed = true) =>
        Show(BindableModel.CreateCSharpDraft(startWithOnPressed), label, parameters, saveDraft);



    // e.g. a chat command's pattern changed, so what it captures did too
    public void SetParameters(IReadOnlyList<ParameterInfo>? parameters)
    {
        Parameters = parameters ?? [];
        WriteScriptParameters();

        foreach (var row in TestParameters) row.Edited -= OnTestParameterEdited;
        TestParameters.Clear();
        foreach (var parameter in Parameters)
        {
            var row = new TestParameterViewModel(parameter, TestValues.TryGetValue(parameter.Name, out var typed) ? typed : SampleFor(parameter));
            row.Edited += OnTestParameterEdited;
            TestParameters.Add(row);
        }
    }



    // stops editing, a draft that was never changed is thrown away (a saved binding isn't touched)
    public void ClearBindable()
    {
        var oldSlot = RootSlot;
        RootSlot = null;
        oldSlot?.Dispose();

        if (_bindable != null && _saveDraft != null)
        {
            _bindable.Changed -= OnDraftChanged;
            _bindable.Dispose();
        }

        if (_bindable != null)
        {
            _bindable.LabelChanged -= OnBindableLabelChanged;
            _bindable.IsDisabledChanged -= OnBindableIsDisabledChanged;
            _bindable.Changed -= OnBindableChanged;
            _bindable.ModeChanged -= OnBindableModeChanged;
            _bindable.ScriptLimitsChanged -= OnBindableScriptLimitsChanged;
        }

        _bindable = null;
        _saveDraft = null;
        HasBindable = false;
        CanEditBindLabel = false;
    }



    // ui events



    [RelayCommand] private void OnParametersTogglePressed() => IsParametersOpen = !IsParametersOpen;



    // Switch to C# / Switch to Blocks: the other one is kept, only the one picked runs. The first switch to C# makes
    // the script file (a draft gets saved by it, like any change)
    [RelayCommand] private void OnModeTogglePressed()
    {
        if (_bindable == null) return;
        if (_bindable.IsCSharp)
        {
            _bindable.SwitchToBlocks();
            return;
        }

        _bindable.SwitchToCSharp();
        if (_bindable.ScriptId is { } id) GlobalContext.ScriptManager?.TryCreateScript(id, Label, IsHeldTrigger);
        WriteScriptParameters();
    }



    // opens the script in VS Code (written from the template again if its file has gone)
    [RelayCommand] private void OnOpenScriptPressed()
    {
        if (_bindable is not { IsCSharp: true }) return;

        _bindable.EnsureScriptId(); // a new binding's first script (a draft is saved by it)
        if (_bindable?.ScriptId is not { } id) return;
        if (GlobalContext.ScriptManager is not { } scripts)
        {
            AppLog.WriteError("can't open script, scripts not set up");
            return;
        }

        if (!scripts.TryCreateScript(id, Label, IsHeldTrigger)) return;
        scripts.UpdateTitle(id, Label);
        WriteScriptParameters();
        scripts.TryOpenInVsCode(id);
    }



    // runs the binding once, like its trigger would, with the Parameters list's values (extra rows win over listed
    // ones with the same name). A disabled binding doesn't run, as for its real trigger
    [RelayCommand] private void OnTestPressed()
    {
        if (_bindable == null) return;

        var parameters = new Dictionary<string, string>();
        foreach (var row in TestParameters) parameters[row.Name] = row.Value;
        foreach (var row in ExtraParameters.Where(r => r.Name.Trim() != "")) parameters[row.Name.Trim()] = row.Value;

        _bindable.TriggerOnce(parameters);
    }



    private void OnTestParameterEdited()
    {
        foreach (var row in TestParameters) TestValues[row.Name] = row.Value;
    }



    // like a growing list: an emptied row goes (unless it's the last), typing in the last adds a new empty one
    private void OnExtraParameterEdited()
    {
        for (var i = ExtraParameters.Count - 2; i >= 0; i--)
            if (ExtraParameters[i].IsEmpty) RemoveExtra(ExtraParameters[i]);

        if (ExtraParameters.Count == 0 || !ExtraParameters[^1].IsEmpty) AddExtra("", "");

        ExtraTestValues.Clear();
        ExtraTestValues.AddRange(ExtraParameters.Where(r => !r.IsEmpty).Select(r => (r.Name, r.Value)));
    }



    // typing in the label box (a draft with a block gets saved by its first change, like any other edit)
    partial void OnBindLabelChanged(string value)
    {
        if (_labelBlocker.IsBlocked()) return;
        _bindable?.SetLabel(value);
    }



    // the block list column, bound two-way: no room at all while the script is picked (blocks have nowhere to go there),
    // the saved width again on switching back
    public GridLength BlockListColumnWidth
    {
        get => IsCSharp ? new GridLength(0) : BlockListWidth;
        set { if (!IsCSharp) BlockListWidth = value; }
    }



    public double BlockListMinWidth => IsCSharp ? 0 : 100;



    // the block list splitter was dragged
    partial void OnBlockListWidthChanged(GridLength value)
    {
        if (value.IsAbsolute) _layout.SetPanelSize(WindowLayoutModel.BlockListPanel, value.Value);
    }



    // model events



    // the first change to a draft saves it
    private void OnDraftChanged()
    {
        // e.g. the default On Pressed was deleted, there's still nothing worth saving
        if (_bindable == null || _saveDraft == null || !_bindable.HasContent) return;

        var save = _saveDraft;
        _bindable.Changed -= OnDraftChanged;
        _saveDraft = null;

        // couldn't save it (already logged), it stays a draft
        if (!save(_bindable))
        {
            _saveDraft = save;
            _bindable.Changed += OnDraftChanged;
        }

        UpdateCanEditBindLabel();
    }



    // the label changed somewhere else (e.g. code, or the binding moved), show it without writing it back
    private void OnBindableLabelChanged()
    {
        _labelBlocker.Block();
        BindLabel = _bindable?.Label ?? "";
        _labelBlocker.Unblock();
    }



    private void OnBindableIsDisabledChanged(bool isDisabled) => IsBindDisabled = isDisabled;



    private void OnBindableModeChanged()
    {
        IsCSharp = _bindable?.IsCSharp ?? false;
        UpdateOutput();
    }



    private void OnScriptOutputChanged(string id)
    {
        if (id == _bindable?.ScriptId) UpdateOutput();
    }



    // what the script's compiles, Prints and errors said this session, one text like the console's (so it can be
    // selected across lines)
    private void UpdateOutput()
    {
        var lines = _bindable?.ScriptId is { } id ? GlobalContext.ScriptManager?.Output(id) : null;
        Output = string.Join('\n', lines ?? []);
    }



    // Clear above the output
    [RelayCommand] private void OnClearOutputPressed()
    {
        if (_bindable?.ScriptId is { } id) GlobalContext.ScriptManager?.ClearOutput(id);
    }



    // a C# binding's typed parameters (its script's P) follow its Parameters list
    private void WriteScriptParameters()
    {
        if (_bindable is not { IsCSharp: true, ScriptId: { } id }) return;
        GlobalContext.ScriptManager?.WriteParameters(id, Parameters);
    }



    private void OnBindableScriptLimitsChanged()
    {
        var limits = _bindable?.ScriptLimits ?? ScriptLimits.Default;
        LoopLimitInput = LimitText(limits.LoopSeconds);
        RunLimitInput = LimitText(limits.RunSeconds);
        LockWaitInput = LimitText(limits.LockWaitSeconds);
    }



    // a limit box was left (Enter or clicking away): seconds, or empty / 0 / "off" for none; text that isn't a number
    // and a value the binding refuses are put back
    public void Commit()
    {
        if (_bindable == null) return;

        var limits = _bindable.ScriptLimits;
        _bindable.TrySetScriptLimits(new(
            ReadLimit(LoopLimitInput, limits.LoopSeconds),
            ReadLimit(RunLimitInput, limits.RunSeconds),
            ReadLimit(LockWaitInput, limits.LockWaitSeconds)));
        OnBindableScriptLimitsChanged();
    }



    // e.g. its last block was removed
    private void OnBindableChanged() => UpdateCanEditBindLabel();



    private void UpdateCanEditBindLabel() => CanEditBindLabel = _bindable != null && _saveDraft == null && _bindable.HasContent;



    // something else (e.g. an action) changed the block list width
    private void OnLayoutPanelSizeChanged(string panel, double size)
    {
        if (panel == WindowLayoutModel.BlockListPanel) BlockListWidth = new(size);
    }



    // helpers



    private static string LimitText(double? seconds) => seconds is { } value ? value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "Off";



    private static double? ReadLimit(string text, double? current)
    {
        var trimmed = text.Trim().TrimEnd('s', 'S').Trim();
        if (trimmed == "" || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase)) return null;
        if (!double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)) return current;
        return seconds == 0 ? null : seconds;
    }



    // what Test starts with for a parameter nothing was typed for yet
    private static string SampleFor(ParameterInfo parameter) => parameter.Sample != "" ? parameter.Sample : parameter.Kind switch
    {
        ValueKind.Int or ValueKind.Double => "1",
        ValueKind.Bool => "false",
        _ => "",
    };



    private void AddExtra(string name, string value)
    {
        var row = new TestParameterViewModel(name, value);
        row.Edited += OnExtraParameterEdited;
        ExtraParameters.Add(row);
    }



    private void RemoveExtra(TestParameterViewModel row)
    {
        row.Edited -= OnExtraParameterEdited;
        ExtraParameters.Remove(row);
    }



    private void Show(BindableModel bindable, string label, IReadOnlyList<ParameterInfo>? parameters, Func<BindableModel, bool>? saveDraft)
    {
        ClearBindable();

        _bindable = bindable;
        _saveDraft = saveDraft;
        if (_saveDraft != null) _bindable.Changed += OnDraftChanged;

        RootSlot = new BlockSlotListViewModel(bindable.Root);
        Label = label;
        _bindable.LabelChanged += OnBindableLabelChanged;
        _bindable.IsDisabledChanged += OnBindableIsDisabledChanged;
        _bindable.Changed += OnBindableChanged;
        _bindable.ModeChanged += OnBindableModeChanged;
        _bindable.ScriptLimitsChanged += OnBindableScriptLimitsChanged;
        OnBindableLabelChanged();
        OnBindableModeChanged();
        OnBindableScriptLimitsChanged();
        if (bindable.IsCSharp && bindable.ScriptId is { } scriptId) GlobalContext.ScriptManager?.UpdateTitle(scriptId, label);
        UpdateCanEditBindLabel();
        IsBindDisabled = bindable.IsDisabled;
        SetParameters(parameters);
        HasBindable = true;
    }



    // disposal



    public override void Dispose()
    {
        ClearBindable();

        _layout.PanelSizeChanged -= OnLayoutPanelSizeChanged;
        if (GlobalContext.ScriptManager is { } scripts) scripts.OutputChanged -= OnScriptOutputChanged;
        _palette.Dispose();

        foreach (var row in TestParameters) row.Edited -= OnTestParameterEdited;
        foreach (var row in ExtraParameters) row.Edited -= OnExtraParameterEdited;
    }
}
