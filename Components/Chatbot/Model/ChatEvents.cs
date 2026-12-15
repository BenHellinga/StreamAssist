using System;
using System.Collections.Generic;
using System.Linq;
using StreamAssist.Components.Blocks.Model;

namespace StreamAssist.Components.Chatbot.Model;



// the events that each get one binding (every chat message is one too; redeems have their own rows), and the parameters every chatbot
// trigger gets (shown in the editor's Parameters list). ChatEventManager and TwitchEvent build the real parameters
// from twitch, the Sample... methods build the same ones for the test panels (the engine tests check they all match)
public static class ChatEvents
{
    public const string ChatMessage = "chatMessage"; // every message in your chat, after the chat tree has had it
    public const string Follow = "follow";
    public const string Sub = "sub"; // new subs and shared resubs (gifted subs are left to Gift Subs)
    public const string GiftSubs = "giftSubs";
    public const string Cheer = "cheer";
    public const string Raid = "raid";
    public const string WatchStreak = "watchStreak"; // a viewer shared their watch streak in chat
    public const string StreamOnline = "streamOnline";
    public const string StreamOffline = "streamOffline";
    public const string AdStarted = "adStarted";
    public const string AdEnded = "adEnded"; // twitch doesn't send one: it's the start plus the ad's length (ChatEventManager)
    public const string AppStarted = "appStarted"; // once per launch, after the startup connection attempts (AppStartedManager)



    // the app's own events (the Events tab's App section), the rest come from twitch
    public static bool IsApp(string key) => key == AppStarted;



    // in the order they're shown
    public static readonly IReadOnlyList<(string Key, string Name)> All =
    [
        (ChatMessage, "Chat Message"),
        (Follow, "Follow"),
        (Sub, "Sub"),
        (GiftSubs, "Gift Subs"),
        (Cheer, "Cheer"),
        (Raid, "Raid"),
        (WatchStreak, "Watch Streak"),
        (StreamOnline, "Stream Online"),
        (StreamOffline, "Stream Offline"),
        (AdStarted, "Ad Started"),
        (AdEnded, "Ad Ended"),
        (AppStarted, "App Started"),
    ];



    // parameters



    // every chatbot trigger gets these
    public static readonly IReadOnlyList<ParameterInfo> Common =
    [
        new("channel", ValueKind.Text, "your channel's display name", "TestChannel"),
        new("channelLogin", ValueKind.Text, "your channel's login name (lowercase)", "testchannel"),
        new("channelId", ValueKind.Text, "your channel's twitch id", "0"),
        new("timestamp", ValueKind.Text, "when it happened, e.g. 2026-10-28 18:30:00", "2026-01-01 18:30:00"),
    ];

    private static IReadOnlyList<ParameterInfo> User(string who) =>
    [
        new("user", ValueKind.Text, $"{who}'s display name", "TestUser"),
        new("userLogin", ValueKind.Text, $"{who}'s login name (lowercase)", "testuser"),
        new("userId", ValueKind.Text, $"{who}'s twitch id", "0"),
    ];

    // a chat message (chat commands add rest, and whatever their Parse Parameter blocks and regex groups capture)
    public static readonly IReadOnlyList<ParameterInfo> Chat =
    [
        .. User("the chatter"),
        new("message", ValueKind.Text, "the whole message", "hello chat"),
        new("messageText", ValueKind.Text, "the message without its twitch emotes (other sites' emotes, e.g. 7TV, stay)", "hello chat"),
        new("messageId", ValueKind.Text, "the message's twitch id", "0"),
        new("rewardId", ValueKind.Text, "the reward's twitch id if it was sent with a redeem that asks for text, empty if not"),
        new("color", ValueKind.Text, "the chatter's name color, e.g. #00FF7F (empty if they never picked one)", "#00FF7F"),
        new("badges", ValueKind.Text, "the chatter's badges, e.g. moderator,subscriber"),
        new("isBroadcaster", ValueKind.Bool, "true if it's you"),
        new("isModerator", ValueKind.Bool, "true if the chatter is a moderator"),
        new("isVip", ValueKind.Bool, "true if the chatter is a VIP"),
        new("isSubscriber", ValueKind.Bool, "true if the chatter is subscribed"),
        new("isFirstMessage", ValueKind.Bool, "true if it's the chatter's first message this stream (since it went live, or since the app started if it was already live)"),
        new("fromChannel", ValueKind.Text, "the display name of the channel it was typed in: yours, or another one in a shared chat", "TestChannel"),
        new("fromChannelLogin", ValueKind.Text, "the login name (lowercase) of the channel it was typed in", "testchannel"),
        new("fromChannelId", ValueKind.Text, "the twitch id of the channel it was typed in", "0"),
        .. Common,
    ];

    public static readonly ParameterInfo Rest = new("rest", ValueKind.Text, "the rest of the message after what the command matched");

    public static readonly IReadOnlyList<ParameterInfo> Redeem =
    [
        .. User("the viewer who redeemed it"),
        new("reward", ValueKind.Text, "the reward's title", "Test reward"),
        new("rewardId", ValueKind.Text, "the reward's twitch id", "0"),
        new("cost", ValueKind.Int, "how many channel points it cost", "100"),
        new("input", ValueKind.Text, "what the viewer typed (if the reward asks for text)"),
        .. Common,
    ];



    // the parameters a stream event's binding gets
    public static IReadOnlyList<ParameterInfo> Parameters(string key) => key switch
    {
        ChatMessage => Chat,
        Follow => [.. User("the follower"), .. Common],
        Sub =>
        [
            .. User("the subscriber"),
            new("tier", ValueKind.Int, "1, 2 or 3 (Prime counts as 1)", "1"),
            new("months", ValueKind.Int, "how many months in total, 1 for a new sub", "1"),
            new("streak", ValueKind.Int, "months in a row (empty if they hid it)", "1"),
            new("message", ValueKind.Text, "their resub message (empty for a new sub)", "hello chat"),
            .. Common,
        ],
        GiftSubs =>
        [
            .. User("the gifter (\"Anonymous\" if hidden)"),
            new("count", ValueKind.Int, "how many subs they gifted this time", "5"),
            new("tier", ValueKind.Int, "1, 2 or 3", "1"),
            new("anonymous", ValueKind.Bool, "true if the gifter is hidden"),
            new("totalGifted", ValueKind.Int, "how many they've gifted in total (empty if hidden)", "5"),
            .. Common,
        ],
        Cheer =>
        [
            .. User("the cheerer (\"Anonymous\" if hidden)"),
            new("bits", ValueKind.Int, "how many bits", "100"),
            new("message", ValueKind.Text, "the cheer message", "hello chat"),
            new("anonymous", ValueKind.Bool, "true if the cheerer is hidden"),
            .. Common,
        ],
        Raid => [.. User("the raider"), new("viewers", ValueKind.Int, "how many viewers came with the raid", "5"), .. Common],
        WatchStreak =>
        [
            .. User("the viewer"),
            new("streak", ValueKind.Int, "how many of your streams in a row they've watched (Twitch only sends milestones, e.g. 3, 5, 10)", "5"),
            new("points", ValueKind.Int, "the channel points Twitch gave them for it", "350"),
            new("message", ValueKind.Text, "what they typed with it (empty if nothing)", "hello chat"),
            .. Common,
        ],
        AdStarted or AdEnded =>
        [
            new("seconds", ValueKind.Int, "how long the ad break is", "90"),
            new("automatic", ValueKind.Bool, "true if twitch started it on its own (ads scheduled in the Ads Manager), false if you or an editor ran it"),
            .. Common,
        ],
        AppStarted => [new("timestamp", ValueKind.Text, "when it started, e.g. 2026-10-28 18:30:00", "2026-01-01 18:30:00")],
        _ => Common,
    };



    // made-up parameters for testing a binding without twitch: amount is used as months/count/bits/viewers/cost, text as message/input
    public static Dictionary<string, string> SampleParameters(string? key, string user, string amount, string tier, string text, string? reward = null)
    {
        if (key == ChatMessage) return SampleChatParameters(user, text, isModerator: false, isVip: false, isSubscriber: false);

        var login = user.ToLowerInvariant().Replace(" ", "");
        var parameters = new Dictionary<string, string>
        {
            ["channel"] = "TestChannel",
            ["channelLogin"] = "testchannel",
            ["channelId"] = "0",
            ["timestamp"] = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["user"] = user,
            ["userLogin"] = login,
            ["userId"] = "0",
        };

        switch (key)
        {
            case Sub:
                parameters["tier"] = tier;
                parameters["months"] = amount;
                parameters["streak"] = amount;
                parameters["message"] = text;
                break;

            case GiftSubs:
                parameters["count"] = amount;
                parameters["tier"] = tier;
                parameters["anonymous"] = "false";
                parameters["totalGifted"] = amount;
                break;

            case Cheer:
                parameters["bits"] = amount;
                parameters["message"] = text;
                parameters["anonymous"] = "false";
                break;

            case Raid:
                parameters["viewers"] = amount;
                break;

            case AdStarted or AdEnded:
                parameters["seconds"] = amount;
                parameters["automatic"] = "false";
                break;

            case WatchStreak:
                parameters["streak"] = amount;
                parameters["points"] = "350";
                parameters["message"] = text;
                break;

            case null: // a redeem
                parameters["reward"] = reward ?? "";
                parameters["rewardId"] = "0";
                parameters["cost"] = amount;
                parameters["input"] = text;
                break;
        }

        // only what the real event has (e.g. Stream Online has no user)
        var listed = (key == null ? Redeem : Parameters(key)).Select(p => p.Name).ToHashSet();
        foreach (var name in parameters.Keys.Where(name => !listed.Contains(name)).ToList())
            parameters.Remove(name);

        return parameters;
    }



    // a run that a chat message started (a chat command, or the test panel), e.g. so its failures stay quiet
    public static bool IsFromChat(IReadOnlyDictionary<string, string> parameters) => parameters.ContainsKey("messageId");



    // a made-up chat message's parameters for the chat command test panel (the same names TwitchEvent.ChatParameters gives)
    public static Dictionary<string, string> SampleChatParameters(string user, string message, bool isModerator, bool isVip, bool isSubscriber, bool isFirstMessage = false)
    {
        var badges = new List<string>();
        if (isModerator) badges.Add("moderator");
        if (isVip) badges.Add("vip");
        if (isSubscriber) badges.Add("subscriber");

        var parameters = SampleParameters(Follow, user, "", "", "");
        parameters["message"] = message;
        parameters["messageText"] = message;
        parameters["messageId"] = "0";
        parameters["rewardId"] = "";
        parameters["color"] = "";
        parameters["badges"] = string.Join(",", badges);
        parameters["isBroadcaster"] = "false";
        parameters["isModerator"] = isModerator ? "true" : "false";
        parameters["isVip"] = isVip ? "true" : "false";
        parameters["isSubscriber"] = isSubscriber ? "true" : "false";
        parameters["isFirstMessage"] = isFirstMessage ? "true" : "false";
        parameters["fromChannel"] = parameters["channel"]; // typed in your own chat
        parameters["fromChannelLogin"] = parameters["channelLogin"];
        parameters["fromChannelId"] = parameters["channelId"];
        return parameters;
    }
}



// one stream event's binding slot (e.g. Raid)
public sealed class ChatEventSlot : IDisposable
{
    // private



    private readonly string _key;
    private readonly string _name;
    private readonly ChatTarget _target;



    // public



    public string Key => _key;
    public string Name => _name;
    public ChatTarget Target => _target; // binding only, no chat blocks



    // constructor



    public ChatEventSlot(string key, string name)
    {
        _key = key;
        _name = name;
        _target = new(allowsBlocks: false);
    }



    // disposal



    public void Dispose() => _target.Dispose();
}
