using System.Collections.Generic;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// Chat commands: who may use them (one reply for everyone refused, <see cref="RequireLevelAsync"/>), custom commands
/// (rows of a commands table answered by the chat tree's Command Table block that shows it: command, level, response,
/// count), and filling in a response's variables (<see cref="FillAsync"/>). A command's name is stored without what
/// leads to its Command Table in the chat tree, e.g. "hello" in a table after the ! row; "!hello" and "hello" both find it.
/// </summary>
public interface ICommands
{
    /// <summary>The table custom commands are in unless another is named.</summary>
    const string DefaultTable = "customCommands";



    // levels



    /// <summary>The level of the chatter who started this run (<see cref="UserLevel.Anyone"/> if no chat message did).</summary>
    UserLevel ChatterLevel { get; }

    /// <summary>
    /// Ends this run quietly unless the chatter is at least <paramref name="level"/>, telling them first, e.g.
    /// <c>await Commands.RequireLevelAsync(UserLevel.Vip, "!quote add")</c> replies "Only VIPs or above can use !quote add".
    /// </summary>
    Task RequireLevelAsync(UserLevel level, string command);



    // custom commands



    /// <summary>Every custom command in a table, in its order (none if the table doesn't exist yet).</summary>
    IReadOnlyList<CustomCommand> List(string table = DefaultTable);

    /// <summary>A custom command by name (with or without what leads to its table, e.g. "!hello" or "hello"), null if there's none.</summary>
    CustomCommand? Find(string name, string table = DefaultTable);

    /// <summary>A command's name as the table keeps it: what leads to the table's Command Table block taken off, e.g. "!hello" → "hello".</summary>
    string NameOf(string command, string table = DefaultTable);

    /// <summary>What's typed before the table's commands, from where its Command Table block sits in the chat tree, e.g. "!" ("" if none shows it).</summary>
    string PrefixOf(string table = DefaultTable);

    /// <summary>
    /// Whether this is a command of the chat tree itself (a row that runs a binding, e.g. "!quote"), not a custom one.
    /// Custom commands can't take these names.
    /// </summary>
    bool IsTreeCommand(string command);

    /// <summary>Adds a custom command (the table is made the first time). Refused: it exists, it's a tree command, or the name or response is empty.</summary>
    CommandChange Add(string name, string response, UserLevel level = UserLevel.Anyone, string table = DefaultTable);

    /// <summary>Changes a custom command's response and / or level (null: kept as it is).</summary>
    CommandChange Edit(string name, string? response = null, UserLevel? level = null, string table = DefaultTable);

    /// <summary>Deletes a custom command.</summary>
    CommandChange Delete(string name, string table = DefaultTable);

    /// <summary>
    /// Answers a custom command the way its Command Table block does: checks the chatter's level
    /// (<see cref="RequireLevelAsync"/>), counts the use, fills in its response and sends it.
    /// </summary>
    Task RunAsync(string name, string table = DefaultTable);



    // variables



    /// <summary>
    /// Fills in a response's variables from this run: <c>{user}</c> (any parameter or variable by name), <c>{touser}</c>,
    /// words after the command <c>{1}</c> <c>{2:}</c> <c>{2:4}</c> <c>{1|fallback}</c>, <c>{rest}</c>, <c>{count}</c>,
    /// <c>{random}</c> <c>{random 1-6}</c>, <c>{pick a, b, c}</c>, <c>{eval 2 * {1}}</c>, <c>{time}</c>
    /// <c>{time Europe/London}</c>, <c>{uptime}</c>, <c>{game}</c>, <c>{title}</c>. Variables nest; an unknown one stays as typed.
    /// </summary>
    Task<string> FillAsync(string response);
}



/// <summary>Who a chatter is, lowest to highest; each level includes the ones above it.</summary>
public enum UserLevel
{
    Anyone,
    Subscriber,
    Vip,
    Moderator,
    Broadcaster,
}



/// <summary>A custom command: its name (as the table keeps it), response, level and how often it's been used.</summary>
public sealed record CustomCommand(string Name, string Response, UserLevel Level, int Count);



/// <summary>How adding, editing or deleting a custom command went.</summary>
public enum CommandChange
{
    /// <summary>It's done.</summary>
    Done,

    /// <summary>Adding one that's already in the table.</summary>
    AlreadyExists,

    /// <summary>Editing or deleting one that isn't in the table (and isn't a tree command).</summary>
    NotFound,

    /// <summary>A command of the chat tree itself (e.g. !quote): never a custom one.</summary>
    NotCustom,

    /// <summary>No name, a name with spaces, or no response for a new command.</summary>
    Invalid,
}
