using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Chatbot.ChatBlocks;



// custom commands: the next word is looked up in a Data table (command, level, response, count) and its row answers,
// like a Match Text row that sends one message. Commands are kept without what leads here ("hello" after a ! row), so
// moving the block moves them all. The block shows the table to edit (CommandTableRows); chat changes it through the
// Commands API (e.g. !command add). A word that isn't in the table lets the next row have a turn
public class CommandTableChatBlock : ChatBlock
{
    // info



    [JsonIgnore] public override string Name => "Command Table";
    [JsonIgnore] public override string Description => "Custom commands from a Data table: the next word is looked up in its command column and that row's response is sent (its {variables} filled in, e.g. {user}, {1}, {count}, {eval ...}), if the chatter's level is at least the row's (below it they're told who can). Commands leave out what leads here, so one after a ! row keeps hello for !hello. A word that isn't in the table lets the next row have a turn. Edit the table here, on the Data tab, or from chat with the Commands API (e.g. !command add).";



    // private



    private string _table;
    private readonly CommandTableRows _rows;
    private readonly IReadOnlyList<BlockSlotBase> _slots;
    private readonly CancellationTokenSource _lifetime; // its runs end when it's removed



    // public



    // the Data table its commands are in (made the first time one is added)
    [ConfigurableParameter("Table", ConfiguratorType.Text)] [JsonPropertyName("table")]
    public string Table
    {
        get => _table;
        set
        {
            SetParameter(ref _table, value ?? "");
            _rows.RaiseTableChanged();
        }
    }

    [JsonIgnore] public override IReadOnlyList<BlockSlotBase> Slots => _slots;



    // constructor



    public CommandTableChatBlock()
    {
        _table = ICommands.DefaultTable;
        _rows = new(this);
        _slots = [_rows];
        _lifetime = new();

        TrackSlots();
    }



    // matching



    // the next word (up to a space) is a command of the table: it answers (in the background, like a binding) and the
    // search stops, even if the chatter's level is too low (they're told who can)
    public override bool TryMatch(ChatMatchState state)
    {
        if (ChatText.SkipGap(state.Text, state.Position, nextStartsWithWord: true) is not { } start) return false;

        var end = start;
        while (end < state.Text.Length && !char.IsWhiteSpace(state.Text[end])) end++;
        if (end == start) return false;

        var word = state.Text[start..end];
        var parameters = new Dictionary<string, string>(state.Parameters) { ["rest"] = state.Text[end..] };
        var api = Api(new TriggerContext(TriggerPhase.Once, _lifetime.Token, parameters));
        if (api.Commands.Find(word, _table) == null) return false;

        RaiseTriggered();
        _ = UiThread.Start(() => AnswerAsync(api, word));
        return true;
    }



    // helpers



    private async Task AnswerAsync(CSharp.Api.ScriptApi api, string word)
    {
        try
        {
            await api.Commands.RunAsync(word, _table);
        }
        catch (ScriptStoppedException)
        {
            // refused (the chatter was told), not an error
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // the block was removed
        }
        catch (StreamAssistException ex)
        {
            if (!ex.IsLogged) AppLog.WriteError($"{Name}: {ex.Message} ({word})");
        }
    }



    // disposal



    public override void Dispose()
    {
        _lifetime.Cancel(); // not disposed: a run still finishing may read its token
        base.Dispose();
    }
}



// the inside of a Command Table block: its table's rows, shown to edit (CommandTableViewModel); holds no blocks
public sealed class CommandTableRows(CommandTableChatBlock block) : BlockSlotBase("", typeof(ChatBlock))
{
    public CommandTableChatBlock Block { get; } = block;
    public override IReadOnlyList<BlockModel> Blocks => [];



    public event Action? TableChanged; // the block's Table setting changed: show the other table



    public void RaiseTableChanged() => TableChanged?.Invoke();
    public override void RemoveBlock(BlockModel block) { }
    public override void Dispose() { }
}
