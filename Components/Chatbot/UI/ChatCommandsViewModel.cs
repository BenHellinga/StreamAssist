using System;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Blocks.UI;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Shell;

namespace StreamAssist.Components.Chatbot.UI;



// the Chat tab: the chat command tree, with its own chat block list beside it
// the collapsible test panel sends a made-up chat message through the tree, like a real one
public partial class ChatCommandsViewModel : ViewModelBase
{
    // private



    private readonly ChatbotComponentModel _model;
    private readonly WindowLayoutModel _layout;
    private readonly BlockSlotViewModel _root;
    private readonly BlockPaletteViewModel _chatPalette;

    [ObservableProperty] private GridLength _chatBlockListWidth; // bound two-way to the chat block list column

    [ObservableProperty] private bool _isTestOpen;
    [ObservableProperty] private string _testUser;
    [ObservableProperty] private string _testMessage;
    [ObservableProperty] private bool _testIsModerator;
    [ObservableProperty] private bool _testIsVip;
    [ObservableProperty] private bool _testIsSubscriber;
    [ObservableProperty] private bool _testIsFirstMessage;
    [ObservableProperty] private string _testResult; // whether the last test message ran a command



    // public



    public BlockSlotViewModel Root => _root;
    public BlockPaletteViewModel ChatPalette => _chatPalette;



    // constructor



    public ChatCommandsViewModel(ChatbotComponentModel model, WindowLayoutModel layout)
    {
        _model = model;
        _layout = layout;
        _root = new(model.Root!); // only made while there's a chat config (see ChatbotComponentViewModel)
        _chatPalette = new(_layout, BlockGroup.Chat);
        _chatBlockListWidth = new(_layout.GetPanelSize(WindowLayoutModel.SideListPanel, 250));

        _isTestOpen = false;
        _testUser = "TestUser";
        _testMessage = "";
        _testIsModerator = false;
        _testIsVip = false;
        _testIsSubscriber = false;
        _testIsFirstMessage = false;
        _testResult = "";

        _layout.PanelSizeChanged += OnLayoutPanelSizeChanged;
    }



    // ui events



    [RelayCommand] private void OnTestTabPressed() => IsTestOpen = !IsTestOpen;



    // treated like a real message: it goes in the chat history (so scripts reading chat, e.g. Twitch.RecentMessages, see
    // it, with its own message id), then through the chat tree (the bot's own messages are the only ones skipped for real).
    // It's typed in your own chat (once you're connected), so From Channel blocks let it through like yours
    [RelayCommand] private void OnSendTestPressed()
    {
        var parameters = ChatEvents.SampleChatParameters(TestUser, TestMessage, TestIsModerator, TestIsVip, TestIsSubscriber, TestIsFirstMessage);
        parameters["messageId"] = $"test-{Guid.NewGuid():N}";
        if (GlobalContext.ChatbotManager?.StreamerLogin is { Length: > 0 } channel)
        {
            parameters["channel"] = parameters["fromChannel"] = channel;
            parameters["channelLogin"] = parameters["fromChannelLogin"] = channel;
        }
        _model.ChatHistory.Add(parameters);
        var ran = _model.TryMatchMessage(new ChatMatchState(TestMessage, 0, parameters));
        TestResult = ran ? "Sent, ran a command" : "Sent, no command matched";
    }



    // a changed message hasn't been tested yet
    partial void OnTestMessageChanged(string value) => TestResult = "";



    // the chat block list splitter was dragged
    partial void OnChatBlockListWidthChanged(GridLength value)
    {
        if (value.IsAbsolute) _layout.SetPanelSize(WindowLayoutModel.SideListPanel, value.Value);
    }



    // model events



    // something else (e.g. an action) changed the chat block list width
    private void OnLayoutPanelSizeChanged(string panel, double size)
    {
        if (panel == WindowLayoutModel.SideListPanel) ChatBlockListWidth = new(size);
    }



    // disposal



    public override void Dispose()
    {
        _layout.PanelSizeChanged -= OnLayoutPanelSizeChanged;

        _root.Dispose();
        _chatPalette.Dispose();
    }
}
