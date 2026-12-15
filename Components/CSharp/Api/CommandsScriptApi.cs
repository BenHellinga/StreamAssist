using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Components.Data.Model;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;
using StreamAssist.Shell;

namespace StreamAssist.Components.CSharp.Api;



// chat commands: levels (ChatLevels has the refusal's wording), custom commands (rows of a Data table, answered by a
// Command Table block), and filling in a response's variables (CommandVariables). Tables and the chat tree are read
// and changed on the UI thread
public sealed class CommandsScriptApi(TriggerContext context) : ScriptApiPart(context), ICommands
{
    private static DataModel Data => Need(GlobalContext.DataModel, "data");



    // levels



    public UserLevel ChatterLevel => ChatLevels.Of(Context.Parameters);



    public async Task RequireLevelAsync(UserLevel level, string command)
    {
        if (ChatLevels.Allows(level, Context.Parameters)) return;

        await new TwitchScriptApi(Context).SendMessageAsync(ChatLevels.Refusal(level, command));
        throw new ScriptStoppedException();
    }



    // custom commands



    public IReadOnlyList<CustomCommand> List(string table = ICommands.DefaultTable) => UiThread.Run<IReadOnlyList<CustomCommand>>(() =>
        [.. TableOf(table).Rows.Select(r => r.Command).Where(c => c.Name != "")]);



    public CustomCommand? Find(string name, string table = ICommands.DefaultTable) => UiThread.Run(() => TableOf(table).Find(name));



    public string NameOf(string command, string table = ICommands.DefaultTable) => UiThread.Run(() => TableOf(table).NameOf(command));



    public string PrefixOf(string table = ICommands.DefaultTable) => UiThread.Run(() => TableOf(table).Prefix);



    public bool IsTreeCommand(string command) => UiThread.Run(() => GlobalContext.ChatbotComponentModel?.IsTreeCommand(command) == true);



    public CommandChange Add(string name, string response, UserLevel level = UserLevel.Anyone, string table = ICommands.DefaultTable) =>
        response.Trim() == "" ? CommandChange.Invalid : Change(table, name, "added", commands => commands.Add(name, response, level));



    public CommandChange Edit(string name, string? response = null, UserLevel? level = null, string table = ICommands.DefaultTable) =>
        response?.Trim() == "" ? CommandChange.Invalid : Change(table, name, "changed", commands => commands.Edit(name, response: response, level: level));



    public CommandChange Delete(string name, string table = ICommands.DefaultTable) =>
        Change(table, name, "deleted", commands => commands.Delete(name));



    // the level is checked first (refused: they're told, the run ends), then it's counted, so {count} includes this use
    public async Task RunAsync(string name, string table = ICommands.DefaultTable)
    {
        var (command, prefix) = UiThread.Run(() => TableOf(table) is var commands ? (commands.Find(name), commands.Prefix) : default);
        if (command == null) throw Error($"no custom command {name.Trim()} in {table}");

        await RequireLevelAsync(command.Level, prefix + command.Name);

        if (command.Response == "") return; // a new one that hasn't been given its response yet

        var count = UiThread.Run(() =>
        {
            var commands = TableOf(table);
            if (commands.Table is not { } found || commands.RowOf(command.Name) is not { } row || found.FindColumn(CustomCommandTable.CountColumn) == null) return command.Count;
            Data.TryChangeValue(found.Name, row.Id, CustomCommandTable.CountColumn, 1);
            return row.Get(CustomCommandTable.CountColumn) as int? ?? command.Count;
        });

        var parameters = new Dictionary<string, string>(Context.Parameters)
        {
            ["count"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["command"] = prefix + command.Name,
        };
        var text = await CommandVariables.FillAsync(command.Response, new CommandVariables.Run(parameters, new ScriptApi(Context)));
        await new TwitchScriptApi(Context).SendMessageAsync(text);
    }



    // variables



    public Task<string> FillAsync(string response) =>
        CommandVariables.FillAsync(response, new CommandVariables.Run(Context.Parameters, new ScriptApi(Context)));



    // helpers



    // the table as chat and runs change it (never undone), its prefix from its first Command Table in the tree
    private static CustomCommandTable TableOf(string table)
    {
        var chat = GlobalContext.ChatbotComponentModel;
        return new(new DataEdits(Data, null), table, chat?.CommandPrefix(table) ?? "", command => chat?.IsTreeCommand(command) == true);
    }



    // a change on the UI thread; one DataModel refused (it logged why) ends the run
    private static CommandChange Change(string table, string name, string what, Func<CustomCommandTable, CommandChange?> change) =>
        UiThread.Run(() => change(TableOf(table))) ?? throw Logged($"command {name.Trim()} not {what}");
}
