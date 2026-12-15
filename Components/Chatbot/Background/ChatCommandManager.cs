using System;
using StreamAssist.Components.Chatbot.Model;

namespace StreamAssist.Components.Chatbot.Background;



// hands every chat message (but the bot's own) to the model: chat history, chat tree, Chat Message event
public class ChatCommandManager : IDisposable
{
    // private



    private readonly ChatbotComponentModel _model;
    private readonly ChatbotManager _manager;



    // constructor



    public ChatCommandManager(ChatbotComponentModel model, ChatbotManager manager)
    {
        _model = model;
        _manager = manager;

        _manager.EventReceived += OnEventReceived;
    }



    // background events



    private void OnEventReceived(TwitchEvent e)
    {
        if (e.Type != TwitchEvent.ChatMessage) return;

        // the bot's own messages never trigger commands (so it can't set itself off)
        if (_manager.BotUserId != null && e.GetString("chatter_user_id") == _manager.BotUserId) return;

        _model.ReceiveChatMessage(e.ChatParameters(_model.ChatHistory.TryAddChatter(e.GetString("chatter_user_id") ?? "")));
    }



    // disposal



    public void Dispose() => _manager.EventReceived -= OnEventReceived;
}
