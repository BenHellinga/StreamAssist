using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Dashboard.Model;
using StreamAssist.Core.Dragging;

namespace StreamAssist.Components.Dashboard.UI;



// one row of a button dock: a named binding's row, plus ▶ to press it and × to delete the row
public partial class DockButtonRowViewModel : NamedBindingRowViewModel
{
    // private



    private readonly DockModel _dock;
    private readonly DockButton _button;

    [ObservableProperty] private bool _canPress; // bound, and the dock is on



    // constructor



    public DockButtonRowViewModel(DockModel dock, DockButton button, IDroppable list) : base(button, list)
    {
        _dock = dock;
        _button = button;

        IsSelected = DockButtonSelection.Selected == _button;
        UpdateCanPress();

        DockButtonSelection.Changed += OnSelectionChanged;
        _dock.IsDisabledChanged += OnDockIsDisabledChanged;
    }



    // public api



    public bool Represents(DockButton button) => button == _button;



    // ui events



    protected override void ToggleSelected() => DockButtonSelection.Toggle(_button);



    [RelayCommand] private void OnPressPressed() => _dock.TryPressButton(_button);



    [RelayCommand] private void OnDeletePressed() => _dock.Buttons.Remove(_button);



    // model events



    protected override void OnStateChanged() => UpdateCanPress();



    private void OnSelectionChanged() => IsSelected = DockButtonSelection.Selected == _button;



    private void OnDockIsDisabledChanged(bool _) => UpdateCanPress();



    // helpers



    private void UpdateCanPress() => CanPress = Bindable != null && !Bindable.IsDisabled && !_dock.IsDisabled;



    // disposal



    public override void Dispose()
    {
        DockButtonSelection.Changed -= OnSelectionChanged;
        _dock.IsDisabledChanged -= OnDockIsDisabledChanged;
        base.Dispose();
    }
}
