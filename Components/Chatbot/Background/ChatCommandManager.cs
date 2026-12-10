using System;
using StreamAssist.Components.Chatbot.Model;

namespace StreamAssist.Components.Chatbot.Background;



// keeps every chat message in the chat history (ChatHistoryModel), then runs it through the chat command trees
// (built-in, then custom), the first path that reaches a binding runs it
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

        var parameters = e.ChatParameters(_model.ChatHistory.TryAddChatter(e.GetString("chatter_user_id") ?? ""));
        _model.ChatHistory.Add(parameters);

        var text = e.GetString("message", "text") ?? "";
        _model.TryMatchMessage(new ChatMatchState(text, 0, parameters));
    }



    // disposal



    public void Dispose() => _manager.EventReceived -= OnEventReceived;
}
