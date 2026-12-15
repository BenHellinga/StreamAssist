using System;
using System.Text.Json.Serialization;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Chatbot.ChatBlocks;

namespace StreamAssist.Components.Chatbot.Model;



// one config of the Chat tab: its chat block tree (custom commands are Data tables its Command Table blocks show).
// Switching configs swaps the tree (see ChatbotComponentModel.ChatConfigs)
public sealed class ChatConfigModel : INamedConfig
{
    // private



    private string _name;
    private readonly BlockSlot _root;



    // public



    [JsonIgnore] public string Name => _name;
    [JsonIgnore] public BlockSlot Root => _root;



    // json



    [JsonInclude] [JsonPropertyName("name")]
    private string JsonName
    {
        get => _name;
        set => _name = value;
    }

    [JsonInclude] [JsonPropertyName("rootBlock")]
    private PendingBlockData? JsonRoot
    {
        get => _root.GetData();
        set => _root.LoadData(value);
    }




    // events



    public event Action? Changed;



    // constructor



    public ChatConfigModel()
    {
        _name = "";
        _root = new("", typeof(ChatBlock));

        // a fresh config tries an empty Match Text on every message (more blocks go next to it in the Try All)
        var tryAll = new TryAllChatBlock();
        tryAll.Children.TryInsertBlock(new MatchTextChatBlock(), 0);
        _root.TrySetBlock(tryAll);

        _root.Changed += OnContentsChanged;
    }



    // public api



    public void SetName(string name)
    {
        if (name == _name) return;

        _name = name;
        Changed?.Invoke();
    }



    // helpers



    private void OnContentsChanged() => Changed?.Invoke();



    // disposal



    public void Dispose()
    {
        _root.Changed -= OnContentsChanged;
        _root.Dispose();
    }
}
