using System;
using System.Text.Json.Serialization;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Components.Blocks.Model;



// a name and the binding it runs (a dock button, a script). A row with no name and no binding is the growing list's
// empty one
public abstract class NamedBinding : IDisposable
{
    // private



    private string _name;
    private BindableModel? _bindable;



    // public



    public string Name => _name;
    public BindableModel? Bindable => _bindable;
    public bool IsEmpty => _name == "" && _bindable == null;



    // events



    public event Action? NameChanged;
    public event Action? BindableChanged; // bound, unbound, or a different binding
    public event Action? Changed; // anything saved changed (the name, the binding or its blocks)



    // constructor



    protected NamedBinding()
    {
        _name = "";
        _bindable = null;
    }



    // what it is in error messages ("button", "script")
    protected abstract string Kind { get; }



    // public api



    public void SetName(string name)
    {
        if (name == _name) return;

        _name = name;
        NameChanged?.Invoke();
        Changed?.Invoke();
    }



    public bool TryBind(BindableModel bindable)
    {
        if (_bindable != null)
        {
            AppLog.WriteError($"can't bind {Kind} '{_name}', already bound");
            return false;
        }

        Bind(bindable);
        return true;
    }



    // the binding goes (and is disposed, which stops its runs)
    public void Unbind()
    {
        if (_bindable == null) return;

        var old = _bindable;
        _bindable = null;
        old.Changed -= OnBindableChanged;
        old.AttachUnbindSelf(null);

        BindableChanged?.Invoke();
        Changed?.Invoke();
        old.Dispose();
    }



    // helpers



    private void Bind(BindableModel bindable)
    {
        _bindable = bindable;
        _bindable.AttachUnbindSelf(Unbind); // a binding whose blocks are all removed goes away, like an empty key
        _bindable.Changed += OnBindableChanged;

        BindableChanged?.Invoke();
        Changed?.Invoke();
    }



    private void OnBindableChanged() => Changed?.Invoke();



    // json



    public NamedBindingData GetData() => new() { Name = _name, Bindable = _bindable };



    public void LoadData(NamedBindingData data)
    {
        _name = data.Name;
        if (data.Bindable == null) return;

        if (data.Bindable.HasContent) Bind(data.Bindable);
        else data.Bindable.Dispose();
    }



    // disposal



    public void Dispose()
    {
        if (_bindable == null) return;

        _bindable.Changed -= OnBindableChanged;
        _bindable.Dispose();
    }
}



// how a named binding is saved
public class NamedBindingData
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("bindable")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BindableModel? Bindable { get; set; }
}
