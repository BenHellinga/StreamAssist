using System;
using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using System.Text.Json.Serialization;
using System.Collections.Generic;
using StreamAssist.Components.Audio.Background;

namespace StreamAssist.Components.Audio.Actions;



public class PlaySoundAction : ActionBlock
{
    // info



    [JsonIgnore] public override string Name => "Play Sound";
    [JsonIgnore] public override string Description => "Plays an .mp3 or .wav file. A folder (e.g. Sounds/hype) plays one of its sounds at random, each as likely as the [number] its name ends with (e.g. laugh1 [200].wav; none counts as 1). Volume is 0 to 1 (kept to that range), typed or from a block. It goes to the sound dock named in Dock (empty: the built-in Sounds dock, where sounds play at once, over each other; No Dock: straight away, where nothing can stop it, e.g. for lots of short sounds), where it can be skipped or stopped; a dock with Wait Until Done plays it after the sounds before it.";
    [JsonIgnore] public override BlockGroup Group => BlockGroup.App;



    // private



    private string _filepath;
    private readonly ValueSlot<double> _volume;
    private readonly ValueSlot<string> _dock;
    private readonly MenuSlot _outputDevice;
    private readonly IReadOnlyList<BlockSlotBase> _slots;



    // public



    [ConfigurableParameter("Filepath", ConfiguratorType.Filepath)] [JsonPropertyName("filepath")]
    public string Filepath
    {
        get => _filepath;
        set => SetParameter(ref _filepath, value);
    }


    [JsonIgnore] public override IReadOnlyList<BlockSlotBase> Slots => _slots;
    [JsonIgnore] public override int SlotsBeforeSettings => 0; // the file first



    // json



    [JsonInclude] [JsonPropertyName("outputDevice")]
    private ValueSlotData JsonOutputDevice
    {
        get => _outputDevice.GetData();
        set => _outputDevice.LoadData(value);
    }

    [JsonInclude] [JsonPropertyName("volume")]
    private ValueSlotData JsonVolume
    {
        get => _volume.GetData();
        set => _volume.LoadData(value);
    }

    [JsonInclude] [JsonPropertyName("dock")]
    private ValueSlotData JsonDock
    {
        get => _dock.GetData();
        set => _dock.LoadData(value);
    }



    // constructor



    public PlaySoundAction()
    {
        _filepath = "";
        _volume = new("Volume");
        _outputDevice = new("Output Device", GetOutputDeviceMenuItems, "Default", isFixed: false);
        _dock = new("Dock");
        _slots = [_outputDevice, _volume, _dock];

        _volume.SetText("1");

        TrackSlots();
    }



    // public



    public static List<string> GetOutputDeviceMenuItems()
    {
        var list = new List<string>() { "Default" };
        list.AddRange(AudioHelper.GetDeviceNames());
        return list;
    }



    // execute



    protected override async Task ExecuteAsync(TriggerContext context)
    {
        var outputDevice = await _outputDevice.EvaluateAsync(context);
        var volume = await _volume.EvaluateAsync(context);
        var dock = await _dock.EvaluateAsync(context);
        await Api(context).Sound.PlayAsync(_filepath, volume, dock, outputDevice);
    }
}