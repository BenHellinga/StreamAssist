using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using StreamAssist.Core.Mvvm;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.OutputConsole.Model;

namespace StreamAssist.Components.Input.Model;



// the tab's configs, one in use: each has its own input device boxes (device, layout, on / off, collapsed, keys), and
// the boxes shown and listened to are the config in use's (with no config there are none: nothing runs)
public class InputListModel : ModelBase
{
    // constants



    public const string NoneDevice = "None"; // reserved for ui



    // private



    private IReadOnlyList<InputDeviceModel>? _devices;
    private readonly ConfigSet<InputConfigModel> _configs;



    // public



    [JsonIgnore] public ConfigSet<InputConfigModel> Configs => _configs;
    [JsonIgnore] public IReadOnlyList<InputSlotModel> Slots => _configs.Selected?.Slots ?? []; // the config in use's
    [JsonIgnore] public IReadOnlyList<InputDeviceModel>? Devices => _devices;



    // json



    [JsonInclude] [JsonPropertyName("configs")]
    private List<InputConfigModel> JsonConfigs
    {
        get => _configs.Items.ToList();
        set => _configs.LoadItems(value);
    }

    [JsonInclude] [JsonPropertyName("config")]
    private string? JsonConfig
    {
        get => _configs.SelectedName;
        set => _configs.LoadSelected(value);
    }



    // events



    public event Action<InputSlotModel, int>? SlotCreated; // the slot, where it went
    public event Action<InputSlotModel, int, int>? SlotMoved; // the slot, where it was, where it is now
    public event Action<InputSlotModel>? SlotDeleted; // before it's disposed
    public event Action? SlotsReplaced; // another config is in use (or none): a whole other list of boxes
    public event Action? DevicesChanged; // the keyboards plugged in changed (each slot has looked for its own again)
    public event Action? Changed; // the configs' contents, the config in use, or which configs there are changed (saved)



    // constructor



    public InputListModel()
    {
        _configs = new("input config", () => new InputConfigModel());
        _devices = null; // set later through AttachDevices

        _configs.SelectedChanged += OnSelectedConfigChanged;
        _configs.Changed += OnConfigsChanged;
    }



    // attach devices



    // the devices plugged in: at startup (after the configs are loaded), and again whenever one is plugged in or removed
    // (InputComponentManager passes DeviceInputManager's list). Only the config in use's boxes look for theirs (another
    // config's do when it's switched to), so a config not in use says nothing about its devices
    public void AttachDevices(IReadOnlyList<InputDeviceModel> devices)
    {
        var changed = _devices != null;
        _devices = devices;

        foreach (var slot in Slots)
            slot.AttachDevices(_devices);

        if (changed) DevicesChanged?.Invoke();
    }



    // every binding the boxes show (their keys in the config in use), e.g. for a script finding one by label
    public IEnumerable<BindableModel> BindablesInUse() => Slots.SelectMany(slot => slot.Keys.Keybinds.Values);



    // slot management



    // a keyboard box at the end of the config in use
    public bool TryCreateSlot(out InputSlotModel slot) => TryCreateSlot(InputSlotModel.KeyboardLayout, Slots.Count, out slot);



    // a box of this layout (the Input tab's device cards) in the config in use, before the one now at index (the
    // list's length = at the end)
    public bool TryCreateSlot(string layout, int index, out InputSlotModel slot)
    {
        slot = null!;
        if (_configs.Selected is not { } config)
        {
            AppLog.WriteError("can't add input device, no input config");
            return false;
        }

        if (!InputSlotModel.Layouts.Contains(layout))
        {
            AppLog.WriteError($"no input device layout '{layout}'");
            return false;
        }

        slot = new InputSlotModel(_devices, layout);
        index = Math.Clamp(index, 0, config.Slots.Count);
        config.Insert(slot, index);
        SlotCreated?.Invoke(slot, index);
        return true;
    }



    // a new box like a copied one (pasted): its layout, on / off, and copies of its keys' bindings (the device is left
    // for the user to pick)
    public bool TryCreateSlotCopy(string layout, bool isDisabled, IReadOnlyDictionary<ushort, BindableModel> keybinds, int index)
    {
        if (_configs.Selected == null)
        {
            AppLog.WriteError("can't paste an input device, no input config");
            return false;
        }

        if (!TryCreateSlot(layout, index, out var slot)) return false;

        slot.SetIsDisabled(isDisabled);
        var keys = slot.Keys;
        foreach (var (vk, bindable) in keybinds)
        {
            var copy = BindableModel.DeepCopy(bindable);
            if (!keys.TryBindKey(vk, copy)) copy.Dispose();
        }

        return true;
    }



    // a slot to just before the one now at index (the list's length = last), e.g. dragged there to reorder
    public bool TryMoveSlot(InputSlotModel slot, int index)
    {
        var from = _configs.Selected?.IndexOf(slot) ?? -1;
        if (from < 0)
        {
            AppLog.WriteError("can't move input device, not in the config in use");
            return false;
        }

        var to = Math.Clamp(index > from ? index - 1 : index, 0, Slots.Count - 1);
        if (to == from) return true;

        _configs.Selected!.Move(from, to);
        SlotMoved?.Invoke(slot, from, to);
        return true;
    }



    // its keys go with it
    public bool TryDeleteSlot(InputSlotModel slot)
    {
        if (!Slots.Contains(slot)) return true; // already gone, nothing to say

        DeleteSlot(slot);
        return true;
    }



    private void DeleteSlot(InputSlotModel slot)
    {
        SlotDeleted?.Invoke(slot);
        _configs.Selected!.Remove(slot);
    }



    // model events



    // the boxes now in use look for their devices (the ones plugged in may have changed since they last did)
    private void OnSelectedConfigChanged(InputConfigModel? _, InputConfigModel? __)
    {
        if (_devices != null)
            foreach (var slot in Slots)
                slot.AttachDevices(_devices);

        SlotsReplaced?.Invoke();
    }



    private void OnConfigsChanged() => Changed?.Invoke();



    // disposal



    public override void Dispose()
    {
        _configs.SelectedChanged -= OnSelectedConfigChanged;
        _configs.Changed -= OnConfigsChanged;

        _configs.Dispose(); // each config disposes its boxes
    }
}
