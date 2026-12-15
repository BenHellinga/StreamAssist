using System;
using System.Collections.Generic;
using System.Linq;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Data.Model;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Chatbot.Model;



// one table of custom commands (a Data table: command, level, response, count, answered by a Command Table block) and
// the rules for changing it, the same for every way in: the C# API (chat, runs: its DataEdits records nothing) and a
// Command Table block's rows (recorded, so Ctrl+Z undoes them). A command is kept without what's typed before it
// (Prefix, e.g. "!"): "!hello" and "hello" are the same one. One the chat tree answers itself (IsTreeCommand) is never
// a custom one. Changes return why they didn't happen (chat says it, the block logs it with Describe), null when DataModel refused
// (it logged why)
public sealed class CustomCommandTable(DataEdits edits, string table, string prefix, Func<string, bool> isTreeCommand)
{
    // constants



    // its columns (made with it; one made by hand needs at least command and response)
    public const string CommandColumn = "command";
    public const string LevelColumn = "level";
    public const string ResponseColumn = "response";
    public const string CountColumn = "count";

    private static readonly (string Name, ValueKind Kind)[] Columns =
    [
        (CommandColumn, ValueKind.Text),
        (LevelColumn, ValueKind.Text),
        (ResponseColumn, ValueKind.Text),
        (CountColumn, ValueKind.Int),
    ];



    // public



    public string Name => table.Trim();
    public string Prefix => prefix;
    public TableModel? Table => edits.Model.FindTable(table);



    // reading



    public IReadOnlyList<(TableRow Row, CustomCommand Command)> Rows => Table is { } found
        ? [.. found.Rows.Select(row => (row, Read(row)))]
        : [];



    public CustomCommand? Find(string command) => RowOf(NameOf(command)) is { } row ? Read(row) : null;



    public TableRow? RowOf(string name) => Table?.Rows.FirstOrDefault(row => string.Equals(TextOf(row, CommandColumn), name.Trim(), StringComparison.OrdinalIgnoreCase));



    // the command without its prefix ("!hello" → "hello")
    public string NameOf(string command)
    {
        var name = command.Trim();
        return prefix != "" && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..].Trim() : name;
    }



    // a row as a command; a level that isn't one is the streamer's only (safest), an empty one anyone's
    public static CustomCommand Read(TableRow row) => new(
        TextOf(row, CommandColumn),
        TextOf(row, ResponseColumn),
        ChatLevels.Parse(TextOf(row, LevelColumn)) ?? UserLevel.Broadcaster,
        row.Get(CountColumn) is int count ? count : 0);



    public static string TextOf(TableRow row, string column) => row.Get(column) is { } value ? ValueTypes.ToText(value).Trim() : "";



    // changing



    // the table is made (with its columns) the first time; Invalid: empty or has spaces. The response may be empty
    // here (the block's new row is filled in after), chat's add asks for one itself
    public CommandChange? Add(string command, string response, UserLevel level)
    {
        var name = NameOf(command);
        if (!IsName(name)) return CommandChange.Invalid;
        if (isTreeCommand(prefix + name)) return CommandChange.NotCustom;
        if (RowOf(name) != null) return CommandChange.AlreadyExists;
        if (!TryEnsureTable(out var found)) return null;

        var added = edits.TryAddRow(found.Name, out _,
            (CommandColumn, name), (LevelColumn, ChatLevels.NameOf(level)), (ResponseColumn, response.Trim()), (CountColumn, 0));
        return added ? CommandChange.Done : null;
    }



    // only what's given changes (a new name, response or level); NotCustom / NotFound when it isn't in the table
    public CommandChange? Edit(string command, string? newName = null, string? response = null, UserLevel? level = null)
    {
        var name = NameOf(command);
        if (Missing(name) is { } missing) return missing;
        var row = RowOf(name)!;

        if (newName != null)
        {
            var renamed = NameOf(newName);
            if (!IsName(renamed)) return CommandChange.Invalid;
            if (!string.Equals(renamed, name, StringComparison.OrdinalIgnoreCase))
            {
                if (isTreeCommand(prefix + renamed)) return CommandChange.NotCustom;
                if (RowOf(renamed) != null) return CommandChange.AlreadyExists;
            }
        }

        var found = Table!;
        using var _ = edits.Group();
        var done = (newName == null || edits.TrySetValue(found.Name, row.Id, CommandColumn, NameOf(newName)))
            && (response == null || edits.TrySetValue(found.Name, row.Id, ResponseColumn, response.Trim()))
            && (level == null || edits.TrySetValue(found.Name, row.Id, LevelColumn, ChatLevels.NameOf(level.Value)));
        return done ? CommandChange.Done : null;
    }



    public CommandChange? Delete(string command)
    {
        var name = NameOf(command);
        if (Missing(name) is { } missing) return missing;
        return edits.TryDeleteRow(Table!.Name, RowOf(name)!.Id) ? CommandChange.Done : null;
    }



    // why a change didn't happen, for the console
    public string? Describe(CommandChange change, string command) => change switch
    {
        CommandChange.Invalid => $"can't use '{command.Trim()}' as a command, no spaces or empty names",
        CommandChange.NotCustom => $"can't use {prefix}{NameOf(command)} as a custom command, the chat tree answers it",
        CommandChange.AlreadyExists => $"can't add {prefix}{NameOf(command)}, already exists",
        CommandChange.NotFound => $"no custom command {prefix}{NameOf(command)}",
        _ => null,
    };



    // helpers



    private static bool IsName(string name) => name != "" && !name.Any(char.IsWhiteSpace);



    // why a command can't be edited or deleted: it's the tree's own, or it isn't there; null if it's in the table
    private CommandChange? Missing(string name)
    {
        if (!IsName(name)) return CommandChange.Invalid;
        if (RowOf(name) != null) return null;
        return isTreeCommand(prefix + name) ? CommandChange.NotCustom : CommandChange.NotFound;
    }



    // the table, made with the commands columns the first time; one that exists gets any of them it's missing
    private bool TryEnsureTable(out TableModel found)
    {
        var data = edits.Model;
        found = null!;
        if (data.FindTable(table) == null && !data.TryCreateTable(table)) return false;
        found = data.FindTable(table)!;
        foreach (var (column, kind) in Columns)
            if (found.FindColumn(column) == null && !data.TryAddColumn(found.Name, column, kind)) return false;
        return true;
    }
}
