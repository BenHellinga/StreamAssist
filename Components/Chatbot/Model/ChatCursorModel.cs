using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamAssist.Components.Chatbot.Model;



public enum ChatCursorMove { Older, Newer, OlderUser, NewerUser, Newest }



// a cursor on recent chat (the chat history), for picking a message or a chatter by keyboard and acting on them (scripts
// do the acting: Twitch.ChatCursor). It only keeps which message it's on and works the rest out from the history when
// asked, so it costs nothing while nothing uses it. At the newest message it follows chat; moved back, it stays on its
// message as chat goes on, until it's moved back to the newest. Your own messages and ones the app removed are skipped
// (the bot's never reach the history). Its message gone from the history: it follows chat again; removed but still
// there: the nearest one left. A note (e.g. "press again to ban") shows with it until it moves. Session-only
public sealed class ChatCursorModel(ChatHistoryModel history)
{
    // private



    private string? _selected; // the message id it's on, null = following chat
    private bool _byUser; // the last move went by chatter: the dock shows the user first
    private string _note = "";



    // public



    public ChatHistoryModel History => history;
    public bool IsByUser => _byUser;
    public string Note => _note;



    // events



    public event Action? Changed; // moved or its note changed (the history has its own Changed)



    // public api



    // the message it's on (null with no messages) and how many it's back from the newest (0 = following chat)
    public IReadOnlyDictionary<string, string>? Selected
    {
        get
        {
            var messages = Visible();
            var at = Index(messages);
            return at < 0 ? null : messages[at];
        }
    }



    public int Back
    {
        get
        {
            var messages = Visible();
            var at = Index(messages);
            return at < 0 ? 0 : messages.Count - 1 - at;
        }
    }



    public void Move(ChatCursorMove move)
    {
        var messages = Visible();
        var at = Index(messages);
        var to = move switch
        {
            ChatCursorMove.Older => at - 1,
            ChatCursorMove.Newer => at + 1,
            ChatCursorMove.OlderUser => OlderUser(messages, at),
            ChatCursorMove.NewerUser => NewerUser(messages, at),
            _ => messages.Count - 1,
        };

        if (messages.Count > 0)
        {
            to = Math.Clamp(to, 0, messages.Count - 1);
            _selected = to == messages.Count - 1 ? null : Id(messages[to]);
        }
        _byUser = move is ChatCursorMove.OlderUser or ChatCursorMove.NewerUser;
        _note = "";
        Changed?.Invoke();
    }



    // shown with the message it's on until it moves ("" clears it)
    public void SetNote(string note)
    {
        if (note == _note) return;
        _note = note;
        Changed?.Invoke();
    }



    // helpers



    // the messages it can be on, oldest first
    private List<IReadOnlyDictionary<string, string>> Visible() =>
        [.. history.Messages.Where(m => !history.IsDeleted(Id(m)) && Get(m, "isBroadcaster") != "true")];



    // where it is (the newest while following, -1 with no messages)
    private int Index(List<IReadOnlyDictionary<string, string>> messages)
    {
        if (_selected == null) return messages.Count - 1;

        var index = messages.FindIndex(m => Id(m) == _selected);
        if (index >= 0) return index;

        // its message was removed but is still in the history: the nearest older one left (or newer); gone: following
        var all = history.Messages.ToList();
        var gone = all.FindIndex(m => Id(m) == _selected);
        var visible = messages.Select(Id).ToHashSet();
        var near = gone < 0 ? null : all.Take(gone).LastOrDefault(m => visible.Contains(Id(m))) ?? all.Skip(gone + 1).FirstOrDefault(m => visible.Contains(Id(m)));
        return near == null ? messages.Count - 1 : messages.FindIndex(m => Id(m) == Id(near));
    }



    // the newest message of the chatter who last talked before the one it's on did (where it is if there's none). Each
    // chatter is one step however much they've said
    private static int OlderUser(List<IReadOnlyDictionary<string, string>> messages, int at)
    {
        if (at < 0) return at;
        var chatters = ChattersNewestFirst(messages);
        var rank = chatters.IndexOf(Get(messages[at], "userLogin"));
        return rank + 1 < chatters.Count ? NewestOf(messages, chatters[rank + 1]) : at;
    }



    // the newest message of the chatter who last talked after the one it's on did (the newest chatter: following chat)
    private static int NewerUser(List<IReadOnlyDictionary<string, string>> messages, int at)
    {
        if (at < 0) return at;
        var chatters = ChattersNewestFirst(messages);
        var rank = chatters.IndexOf(Get(messages[at], "userLogin"));
        return rank > 0 ? NewestOf(messages, chatters[rank - 1]) : messages.Count - 1;
    }



    private static List<string> ChattersNewestFirst(List<IReadOnlyDictionary<string, string>> messages) =>
        [.. Enumerable.Range(0, messages.Count).Select(i => Get(messages[messages.Count - 1 - i], "userLogin")).Distinct()];



    private static int NewestOf(List<IReadOnlyDictionary<string, string>> messages, string login) =>
        messages.FindLastIndex(m => Get(m, "userLogin") == login);



    private static string Id(IReadOnlyDictionary<string, string> message) => Get(message, "messageId");

    private static string Get(IReadOnlyDictionary<string, string> message, string key) => message.TryGetValue(key, out var value) ? value : "";
}
