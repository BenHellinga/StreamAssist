using System;
using System.Collections.Generic;
using System.Linq;
using StreamAssist.Scripting;

namespace StreamAssist.Components.Chatbot.Model;



// who a chatter is, lowest to highest (each level includes the ones above it), read from a chat run's parameters, and
// what everyone refused gets told: the one place to change that wording (Has Permission, Command Table rows and scripts'
// Commands.RequireLevelAsync all go through here)
public static class ChatLevels
{
    // constants



    // in UserLevel's order: the name menus show and tables keep, the chat parameter that says the chatter has it
    // (Anyone: everyone has it), and how a refusal names who may
    private static readonly (string Name, string? Parameter, string Who)[] Levels =
    [
        ("Anyone", null, ""),
        ("Subscriber", "isSubscriber", "Only subs or above"),
        ("VIP", "isVip", "Only VIPs or above"),
        ("Moderator", "isModerator", "Only mods or above"),
        ("Broadcaster", "isBroadcaster", "Only the streamer"),
    ];



    // public api



    public static IReadOnlyList<string> Names { get; } = Levels.Select(l => l.Name).ToList();



    public static string NameOf(UserLevel level) => Levels[(int)level].Name;



    // a level by its name (case ignored); empty is Anyone, anything else unknown is null
    public static UserLevel? Parse(string name)
    {
        var trimmed = name.Trim();
        if (trimmed == "") return UserLevel.Anyone;
        var index = Array.FindIndex(Levels, l => string.Equals(l.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? null : (UserLevel)index;
    }



    // the highest level a chat run's chatter has (Anyone if no chat message started it)
    public static UserLevel Of(IReadOnlyDictionary<string, string> parameters)
    {
        for (var i = Levels.Length - 1; i > 0; i--)
            if (parameters.TryGetValue(Levels[i].Parameter!, out var value) && value == "true")
                return (UserLevel)i;
        return UserLevel.Anyone;
    }



    public static bool Allows(UserLevel level, IReadOnlyDictionary<string, string> parameters) => Of(parameters) >= level;



    // what a chatter below the level is told, e.g. "Only VIPs or above can use !quote add"
    public static string Refusal(UserLevel level, string command) => $"{Levels[(int)level].Who} can use {command.Trim()}";
}
