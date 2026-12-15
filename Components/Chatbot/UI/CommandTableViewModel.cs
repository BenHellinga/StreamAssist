using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Chatbot.ChatBlocks;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Components.Data.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;
using StreamAssist.Shell;

namespace StreamAssist.Components.Chatbot.UI;



// one box of a command row (its name or response): holds what's typed, leaving it (CommitOnLeave) asks for the change,
// then it shows what the table has (a refused one goes back)
public partial class CommandFieldViewModel(string text, Action<string> commit, string placeholder = "") : ObservableObject, ICommitOnLeave
{
    private string _shown = text; // what the table has

    [ObservableProperty] private string _text = text;

    public string Placeholder { get; } = placeholder;

    public void Commit()
    {
        if (Text != _shown) commit(Text);
    }

    public void Show(string text)
    {
        _shown = text;
        Text = text;
    }
}



// one custom command: its name, who may use it and its response, each changed through the table's rules (undoable).
// Clearing the name deletes it, as the − does
public partial class CommandRowViewModel : ObservableObject
{
    // private



    private readonly CommandTableViewModel _list;
    private readonly CallbackBlocker _blocker; // Refresh setting the level isn't a change



    [ObservableProperty] private string _level;



    // public



    public TableRow Row { get; }
    public CommandFieldViewModel Command { get; }
    public CommandFieldViewModel Response { get; }
    public IReadOnlyList<string> Levels => ChatLevels.Names;



    // constructor



    public CommandRowViewModel(TableRow row, CommandTableViewModel list)
    {
        Row = row;
        _list = list;
        _blocker = new();

        var command = CustomCommandTable.Read(row);
        _level = ChatLevels.NameOf(command.Level);
        Command = new(command.Name, text => Change(text.Trim() == "" ? commands => commands.Delete(Name) : commands => commands.Edit(Name, newName: text)));
        Response = new(command.Response, text => Change(commands => commands.Edit(Name, response: text)), "Response…");
    }



    // ui events



    // the dropdown sets this while it's writing it, so a refused level is put back afterwards (it'd ignore it now)
    partial void OnLevelChanged(string value)
    {
        if (_blocker.IsBlocked() || ChatLevels.Parse(value) is not { } level) return;
        Change(commands => commands.Edit(Name, level: level), later: true);
    }



    [RelayCommand] private void OnRemovePressed() => Change(commands => commands.Delete(Name));



    // public api



    // what the table has now
    public void Refresh()
    {
        var command = CustomCommandTable.Read(Row);
        Command.Show(command.Name);
        Response.Show(command.Response);
        _blocker.Block();
        Level = ChatLevels.NameOf(command.Level);
        _blocker.Unblock();
    }



    // helpers



    private string Name => CustomCommandTable.Read(Row).Name;



    private void Change(Func<CustomCommandTable, CommandChange?> change, bool later = false)
    {
        _list.Change(Name, change);
        if (later) Dispatcher.UIThread.Post(Refresh);
        else Refresh();
    }
}



// a Command Table block's rows (shown through the ViewLocator as CommandTableView): a row per command of its table, and
// an empty box under them that adds one. Changes go through CustomCommandTable with the undo history, so Ctrl+Z puts
// them back; changes from chat and runs show up live (they aren't undone)
public partial class CommandTableViewModel : ViewModelBase
{
    // private



    private readonly CommandTableRows _slot;
    private readonly ChatbotComponentModel _chat;
    private readonly DataModel? _data;
    private readonly DataEdits? _edits;



    // public



    public ObservableCollection<CommandRowViewModel> Rows { get; }
    public CommandFieldViewModel NewCommand { get; }



    // constructor



    public CommandTableViewModel(CommandTableRows slot, ChatbotComponentModel chat)
    {
        _slot = slot;
        _chat = chat;
        _data = GlobalContext.DataModel;
        _edits = _data == null ? null : new DataEdits(_data, GlobalContext.UndoHistory);

        Rows = [];
        NewCommand = new("", OnNewCommand, "New command…");

        Rebuild();
        SubscribeToModels();
    }



    // public api



    // a change from one of its rows (or the new box); refused, it's logged why
    public void Change(string command, Func<CustomCommandTable, CommandChange?> change)
    {
        if (_edits == null) return;

        var commands = new CustomCommandTable(_edits, _slot.Block.Table, _chat.CommandPrefix(_slot.Block) ?? "", _chat.IsTreeCommand);
        if (change(commands) is { } result && commands.Describe(result, command) is { } why) AppLog.WriteError(why);
    }



    // ui events



    private void OnNewCommand(string text)
    {
        NewCommand.Show("");
        if (text.Trim() != "") Change(text, commands => commands.Add(text, "", UserLevel.Anyone));
    }



    // model events



    // in id order, like the table
    private void OnRowAdded(TableModel table, TableRow row)
    {
        if (!IsMine(table) || Rows.Any(r => r.Row == row)) return;
        var index = Rows.TakeWhile(r => r.Row.Id < row.Id).Count();
        Rows.Insert(index, new(row, this));
    }



    private void OnRowRemoved(TableModel table, TableRow row)
    {
        if (IsMine(table) && Rows.FirstOrDefault(r => r.Row == row) is { } shown) Rows.Remove(shown);
    }



    private void OnValueChanged(TableModel table, TableRow row, TableColumn column)
    {
        if (IsMine(table)) Rows.FirstOrDefault(r => r.Row == row)?.Refresh();
    }



    private void OnTableChanged(TableModel table) => Rebuild();
    private void OnTableRenamed(TableModel table, string oldName) => Rebuild();
    private void OnColumnsChanged(TableModel table, TableColumn column) => Rebuild();
    private void OnColumnRenamed(TableModel table, TableColumn column, string oldName) => Rebuild();
    private void OnRowsRenumbered(TableModel table, IReadOnlyList<(int Old, int New)> changed) => Rebuild();
    private void OnSlotTableChanged() => Rebuild();



    // helpers



    private bool IsMine(TableModel table) => _data?.FindTable(_slot.Block.Table) == table;



    private void Rebuild()
    {
        Rows.Clear();
        if (_data?.FindTable(_slot.Block.Table) is not { } table) return;
        foreach (var row in table.Rows) Rows.Add(new(row, this));
    }



    // subscriptions



    private void SubscribeToModels()
    {
        _slot.TableChanged += OnSlotTableChanged;
        if (_data == null) return;

        _data.TableAdded += OnTableChanged;
        _data.TableRemoved += OnTableChanged;
        _data.TableRenamed += OnTableRenamed;
        _data.ColumnAdded += OnColumnsChanged;
        _data.ColumnRemoved += OnColumnsChanged;
        _data.ColumnKindChanged += OnColumnsChanged;
        _data.ColumnRenamed += OnColumnRenamed;
        _data.RowAdded += OnRowAdded;
        _data.RowRemoved += OnRowRemoved;
        _data.RowsRenumbered += OnRowsRenumbered;
        _data.ValueChanged += OnValueChanged;
    }



    private void UnsubscribeFromModels()
    {
        _slot.TableChanged -= OnSlotTableChanged;
        if (_data == null) return;

        _data.TableAdded -= OnTableChanged;
        _data.TableRemoved -= OnTableChanged;
        _data.TableRenamed -= OnTableRenamed;
        _data.ColumnAdded -= OnColumnsChanged;
        _data.ColumnRemoved -= OnColumnsChanged;
        _data.ColumnKindChanged -= OnColumnsChanged;
        _data.ColumnRenamed -= OnColumnRenamed;
        _data.RowAdded -= OnRowAdded;
        _data.RowRemoved -= OnRowRemoved;
        _data.RowsRenumbered -= OnRowsRenumbered;
        _data.ValueChanged -= OnValueChanged;
    }



    // disposal



    public override void Dispose() => UnsubscribeFromModels();
}
