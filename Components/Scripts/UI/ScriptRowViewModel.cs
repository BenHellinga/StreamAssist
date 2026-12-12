using System;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Scripts.Model;
using StreamAssist.Core.Dragging;

namespace StreamAssist.Components.Scripts.UI;



// which script's binding is open in the bottom panel editor (at most one, like a selected key or bind box)
public static class ScriptSelection
{
    private static ScriptModel? _selected;

    public static ScriptModel? Selected => _selected;

    public static event Action? Changed;



    // clicking the open bind box again closes it
    public static void Toggle(ScriptModel script) => Set(_selected == script ? null : script);



    public static void Set(ScriptModel? script)
    {
        if (_selected == script) return;

        _selected = script;
        Changed?.Invoke();
    }
}




// one script's row: a named binding's row (Run Script blocks run it)
public sealed class ScriptRowViewModel : NamedBindingRowViewModel
{
    // private



    private readonly ScriptModel _script;



    // constructor



    public ScriptRowViewModel(ScriptModel script, IDroppable list) : base(script, list)
    {
        _script = script;

        IsSelected = ScriptSelection.Selected == _script;

        ScriptSelection.Changed += OnSelectionChanged;
    }



    // public api



    public bool Represents(ScriptModel script) => script == _script;



    // ui events



    protected override void ToggleSelected() => ScriptSelection.Toggle(_script);



    // model events



    private void OnSelectionChanged() => IsSelected = ScriptSelection.Selected == _script;



    // disposal



    public override void Dispose()
    {
        ScriptSelection.Changed -= OnSelectionChanged;
        base.Dispose();
    }
}
