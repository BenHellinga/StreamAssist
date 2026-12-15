using System.Collections.Generic;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Scripting;
using StreamAssist.Shell;
using StreamAssist.Core.Utilities;

namespace StreamAssist.Components.CSharp.Api;



// IChatCursor: the chatbot's ChatCursorModel, read and moved on the UI thread
public sealed class ChatCursorScriptApi(TriggerContext context) : ScriptApiPart(context), IChatCursor
{
    private static ChatCursorModel Cursor => Need(GlobalContext.ChatbotComponentModel, "chatbot").ChatCursor;



    public ChatMessage? Selected => UiThread.Run(() => Cursor.Selected is { } message ? new ChatMessage(new Dictionary<string, string>(message)) : null);

    public int Back => UiThread.Run(() => Cursor.Back);



    public void Older() => Move(ChatCursorMove.Older);
    public void Newer() => Move(ChatCursorMove.Newer);
    public void OlderUser() => Move(ChatCursorMove.OlderUser);
    public void NewerUser() => Move(ChatCursorMove.NewerUser);
    public void Follow() => Move(ChatCursorMove.Newest);



    public void ShowNote(string note) => UiThread.Run(() => Cursor.SetNote(note.Trim()));



    private static void Move(ChatCursorMove move) => UiThread.Run(() => Cursor.Move(move));
}
