using CommunityToolkit.Mvvm.ComponentModel;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Dashboard.UI;



// the Chat Cursor dock's body: where the cursor is, the message and its user (the user first after moving by chatter),
// and its note. It listens to chat only while it's shown in a layout (the cursor itself does nothing on its own)
public partial class ChatCursorDockViewModel : ViewModelBase
{
    // constants



    private const int MaxShown = 200; // characters of a long message



    // private



    private readonly ChatCursorModel? _cursor;

    [ObservableProperty] private string _where = "";
    [ObservableProperty] private string _first = "";
    [ObservableProperty] private string _second = "";
    [ObservableProperty] private string _note = "";



    // constructor



    public ChatCursorDockViewModel(ChatCursorModel? cursor)
    {
        _cursor = cursor;
        Refresh();

        if (_cursor == null) return;
        _cursor.Changed += Refresh;
        _cursor.History.Changed += Refresh;
    }



    // helpers



    private void Refresh()
    {
        if (_cursor?.Selected is not { } message)
        {
            (Where, First, Second, Note) = ("No chat messages yet", "", "", "");
            return;
        }

        var back = _cursor.Back;
        var text = message.TryGetValue("message", out var said) ? said : "";
        if (text.Length > MaxShown) text = text[..MaxShown] + "…";
        var user = $"User: {(message.TryGetValue("user", out var name) ? name : "")}";
        var shown = $"Message: {text}";

        Where = back == 0 ? "Following chat" : back == 1 ? "1 message back" : $"{back} messages back";
        (First, Second) = _cursor.IsByUser ? (user, shown) : (shown, user);
        Note = _cursor.Note;
    }



    // disposal



    public override void Dispose()
    {
        if (_cursor == null) return;
        _cursor.Changed -= Refresh;
        _cursor.History.Changed -= Refresh;
    }
}
