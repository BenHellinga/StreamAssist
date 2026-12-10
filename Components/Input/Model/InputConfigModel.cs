using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using StreamAssist.Components.Blocks.Model;

namespace StreamAssist.Components.Input.Model;



// one config of the Input tab: its own input device boxes, top to bottom, each with its device, layout, on / off,
// collapsed and keys. Switching configs swaps the whole list (see InputListModel.Configs), so configs can have
// different boxes. Only the list changes which boxes it has (through its Try methods, which keep the rules)
public sealed class InputConfigModel : INamedConfig
{
    // private



    private string _name;
    private readonly List<InputSlotModel> _slots;



    // public



    [JsonIgnore] public string Name => _name;
    [JsonIgnore] public IReadOnlyList<InputSlotModel> Slots => _slots;



    // json



    [JsonInclude] [JsonPropertyName("name")]
    private string JsonName
    {
        get => _name;
        set => _name = value;
    }

    [JsonInclude] [JsonPropertyName("slots")]
    private List<InputSlotModel> JsonSlots
    {
        get => _slots;
        set
        {
            foreach (var slot in value)
                Insert(slot, _slots.Count);
        }
    }



    // events



    public event Action? Changed; // anything in it (saved)



    // constructor



    public InputConfigModel()
    {
        _name = "";
        _slots = [];
    }



    // public api



    public void SetName(string name)
    {
        if (name == _name) return;

        _name = name;
        Changed?.Invoke();
    }



    public int IndexOf(InputSlotModel slot) => _slots.IndexOf(slot);



    // the list's (InputListModel) changes to the boxes, already checked there

    internal void Insert(InputSlotModel slot, int index)
    {
        _slots.Insert(index, slot);
        slot.Changed += OnSlotChanged;
        Changed?.Invoke();
    }



    internal void Move(int from, int to)
    {
        var slot = _slots[from];
        _slots.RemoveAt(from);
        _slots.Insert(to, slot);
        Changed?.Invoke();
    }



    // taken out and disposed (its keys' bindings go with it)
    internal void Remove(InputSlotModel slot)
    {
        if (!_slots.Remove(slot)) return;

        slot.Changed -= OnSlotChanged;
        slot.Dispose();
        Changed?.Invoke();
    }



    // model events



    private void OnSlotChanged() => Changed?.Invoke();



    // disposal



    public void Dispose()
    {
        foreach (var slot in _slots)
        {
            slot.Changed -= OnSlotChanged;
            slot.Dispose();
        }

        _slots.Clear();
    }
}
