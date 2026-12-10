using System;
using System.Collections.Generic;
using System.Linq;

namespace StreamAssist.Components.Chatbot.Model;



// the last chat messages (the newest MaxMessages), only while the app runs: twitch has no way to read past chat, so
// the app keeps what it heard. Each is the message's chat parameters (user, message, messageId, ...). Blocks step
// through it by message id, not by position, so a message arriving meanwhile doesn't move what's being looked at.
// It also knows who has chatted this stream (twitch doesn't say whether a message is someone's first): since the
// stream went live, or since the app started if it was already live. Messages the app removed (deleted, or their
// chatter timed out or banned through it) stay, marked deleted (twitch doesn't tell the app about other mods' removals)
public sealed class ChatHistoryModel
{
    // constants



    public const int MaxMessages = 100;



    // private



    private readonly List<IReadOnlyDictionary<string, string>> _messages; // oldest first
    private readonly HashSet<string> _chattersThisStream; // user ids
    private readonly HashSet<string> _deleted; // message ids



    // public



    public IReadOnlyList<IReadOnlyDictionary<string, string>> Messages => _messages;



    // events



    public event Action? Changed;



    // constructor



    public ChatHistoryModel()
    {
        _messages = [];
        _chattersThisStream = [];
        _deleted = [];
    }



    // public api



    // the ChatCommandManager adds every message it hears (its own copy, so later changes to a run's parameters don't reach it)
    public void Add(IReadOnlyDictionary<string, string> parameters)
    {
        _messages.Add(new Dictionary<string, string>(parameters));
        if (_messages.Count > MaxMessages)
        {
            _deleted.Remove(IdOf(_messages[0]));
            _messages.RemoveAt(0);
        }

        Changed?.Invoke();
    }



    // whether the app removed it (deleted it, or timed out / banned its chatter)
    public bool IsDeleted(string messageId) => _deleted.Contains(messageId);



    // the app deleted it
    public void MarkDeleted(string messageId)
    {
        if (_messages.Any(m => IdOf(m) == messageId) && _deleted.Add(messageId)) Changed?.Invoke();
    }



    // the app timed out or banned them (a login, an @ in front is fine; their display name works too): twitch removes
    // their messages from chat
    public void MarkUserRemoved(string user)
    {
        var name = user.Trim().TrimStart('@');
        var added = false;
        foreach (var message in _messages)
            if (Is(message, "userLogin", name) || Is(message, "user", name)) added |= _deleted.Add(IdOf(message));
        if (added) Changed?.Invoke();
    }



    // the ChatCommandManager calls this for every message it hears: true if it's the chatter's first this stream
    public bool TryAddChatter(string userId) => userId != "" && _chattersThisStream.Add(userId);



    // the stream went live: everyone's next message is their first again
    public void StartNewStream() => _chattersThisStream.Clear();



    // the newest message, or by id that one / the one just older / just newer. Stepping past either end stays on the
    // end one; an empty id counts as the newest (so the first step back from nothing shows the newest). The error is
    // for the block to log
    public bool TryFind(ChatHistoryStep step, string messageId, out IReadOnlyDictionary<string, string> message, out string error)
    {
        message = null!;
        error = "";

        if (_messages.Count == 0)
        {
            error = "no chat messages yet";
            return false;
        }

        var id = messageId.Trim();
        if (step == ChatHistoryStep.Newest || id == "")
        {
            message = _messages[^1];
            return true;
        }

        var index = _messages.FindIndex(m => m.TryGetValue("messageId", out var mid) && mid == id);
        if (index < 0)
        {
            error = $"message '{id}' isn't in the chat history (only the last {MaxMessages} are kept)";
            return false;
        }

        index = step switch
        {
            ChatHistoryStep.Older => Math.Max(index - 1, 0),
            ChatHistoryStep.Newer => Math.Min(index + 1, _messages.Count - 1),
            _ => index,
        };

        message = _messages[index];
        return true;
    }



    public void Clear()
    {
        if (_messages.Count == 0) return;

        _messages.Clear();
        _deleted.Clear();
        Changed?.Invoke();
    }



    // helpers



    private static string IdOf(IReadOnlyDictionary<string, string> message) => message.TryGetValue("messageId", out var id) ? id : "";

    private static bool Is(IReadOnlyDictionary<string, string> message, string key, string name) =>
        name != "" && message.TryGetValue(key, out var value) && value.Equals(name, StringComparison.OrdinalIgnoreCase);
}



public enum ChatHistoryStep { Newest, This, Older, Newer }
