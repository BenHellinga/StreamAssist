using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Core.Dragging;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Blocks.UI;



// a named binding's row (a dock button, a script): its name box, then (once it has a name or a binding) a bind box
// like a redeem's (click to edit the binding below, drop a binding on it, edit buttons on hover, it flashes when it runs)
public abstract partial class NamedBindingRowViewModel : ViewModelBase, IDroppable, IEditButtons
{
    // private



    private readonly NamedBinding _item;
    private readonly IDroppable _list; // the rows, which reorder (see PassesOn)
    private BindableModel? _bindable;
    private readonly Flash _flash; // lights up IsTriggered when it runs

    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _showBindBox;
    [ObservableProperty] private bool _isBound;
    [ObservableProperty] private bool _isDisabled;
    [ObservableProperty] private bool _isTriggered;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _bindLabel; // the binding's label as a second line, "" for none



    // public



    public bool CanCollapse => false; // the collapse button is hidden
    public bool IsCollapsed => false;
    public bool CanCopy => true;
    [RelayCommand] private void OnCopyButtonPressed() { if (_bindable != null) BlockClipboard.CopyBindable(_bindable); } // the whole binding, pastes on other keys / bind boxes
    public bool CanToggle => true;



    // constructor



    protected NamedBindingRowViewModel(NamedBinding item, IDroppable list)
    {
        _item = item;
        _list = list;
        _bindable = null;
        _flash = new(isOn => IsTriggered = isOn);

        _name = _item.Name;
        _bindLabel = "";

        SetBindable(_item.Bindable);
        _showBindBox = !_item.IsEmpty;

        _item.NameChanged += OnItemNameChanged;
        _item.BindableChanged += OnItemBindableChanged;
    }



    // for the kinds



    protected BindableModel? Bindable => _bindable;



    // the bind box was clicked: open or close this one in the bottom panel (each kind keeps its own selection)
    protected abstract void ToggleSelected();



    // the name, the binding or its on/off changed (a dock button's ▶ follows them)
    protected virtual void OnStateChanged() { }



    // ui events



    // typing in the box goes straight to the model
    partial void OnNameChanged(string value) => _item.SetName(value ?? "");



    public void OnBindBoxClicked() => ToggleSelected();



    [RelayCommand] private void OnToggleButtonPressed() => _bindable?.SetIsDisabled(!_bindable.IsDisabled);



    [RelayCommand] private void OnRemoveButtonPressed() => _item.Unbind();



    [RelayCommand] private void OnCollapseButtonPressed() { }



    // drag drop: a bind box takes a whole binding (from a key or another bind box) while it has none



    public bool CanAcceptDropPayload(object payload) =>
        payload is BindableDragPayload dragged && dragged.Bindable != _bindable && _item.Bindable == null;



    // another row's binding dropped here moves that whole row before this one (the list handles it)
    public bool PassesOn(object payload) => _list.CanAcceptDropPayload(payload);



    public void OnDroppedOn(object payload, object? zoneContext)
    {
        if (payload is not BindableDragPayload dragged) return;

        var copy = BindableModel.DeepCopy(dragged.Bindable);
        if (!_item.TryBind(copy))
        {
            copy.Dispose();
            return;
        }

        dragged.RemoveFromSource?.Invoke(); // only once the copy is safely bound
    }



    public object? GetDragPayload() => _bindable == null ? null : new BindableDragPayload(_bindable, _item.Unbind);



    // model events



    private void OnItemNameChanged()
    {
        Name = _item.Name;
        ShowBindBox = !_item.IsEmpty;
        OnStateChanged();
    }



    private void OnItemBindableChanged()
    {
        SetBindable(_item.Bindable);
        ShowBindBox = !_item.IsEmpty;
        OnStateChanged();
    }



    private void OnBindableChanged() => IsBound = _bindable?.HasContent ?? false;



    private void OnBindableIsDisabledChanged(bool isDisabled)
    {
        IsDisabled = isDisabled;
        OnStateChanged();
    }



    private void OnBindableLabelChanged() => BindLabel = _bindable?.Label.Trim() ?? "";



    private void OnBindableTriggered() => _flash.Trigger();



    // helpers



    private void SetBindable(BindableModel? bindable)
    {
        if (_bindable != null)
        {
            _bindable.Changed -= OnBindableChanged;
            _bindable.IsDisabledChanged -= OnBindableIsDisabledChanged;
            _bindable.LabelChanged -= OnBindableLabelChanged;
            _bindable.Triggered -= OnBindableTriggered;
        }

        _bindable = bindable;
        IsBound = _bindable?.HasContent ?? false;
        IsDisabled = _bindable?.IsDisabled ?? false;
        BindLabel = _bindable?.Label.Trim() ?? "";

        if (_bindable != null)
        {
            _bindable.Changed += OnBindableChanged;
            _bindable.IsDisabledChanged += OnBindableIsDisabledChanged;
            _bindable.LabelChanged += OnBindableLabelChanged;
            _bindable.Triggered += OnBindableTriggered;
        }
    }



    // disposal



    public override void Dispose()
    {
        _item.NameChanged -= OnItemNameChanged;
        _item.BindableChanged -= OnItemBindableChanged;
        SetBindable(null);
        _flash.Dispose();
    }
}
