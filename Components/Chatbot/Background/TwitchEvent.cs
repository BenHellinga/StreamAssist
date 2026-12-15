using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StreamAssist.Components.Chatbot.Background;



// one event from twitch (chat message, redeem, sub, ...), Type is the eventsub name and Data its payload
// field names are listed at https://dev.twitch.tv/docs/eventsub/eventsub-subscription-types
public sealed class TwitchEvent(string type, JsonElement data, DateTimeOffset timestamp)
{
    // types the chatbot subscribes to
    public const string ChatMessage = "channel.chat.message";
    public const string ChatNotification = "channel.chat.notification";
    public const string Redemption = "channel.channel_points_custom_reward_redemption.add";
    public const string Subscribe = "channel.subscribe";
    public const string SubscriptionGift = "channel.subscription.gift";
    public const string Resubscribe = "channel.subscription.message";
    public const string Cheer = "channel.cheer";
    public const string Raid = "channel.raid";
    public const string Follow = "channel.follow";
    public const string StreamOnline = "stream.online";
    public const string StreamOffline = "stream.offline";
    public const string AdBreakBegin = "channel.ad_break.begin";



    public string Type { get; } = type;
    public JsonElement Data { get; } = data;
    public DateTimeOffset Timestamp { get; } = timestamp; // when twitch sent it



    // reads a (nested) text field, e.g. GetString("message", "text"), null if it's missing
    public string? GetString(params string[] path)
    {
        var current = Data;

        foreach (var name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current)) return null;
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => current.ToString(),
        };
    }



    // the message without its twitch emotes (twitch splits a message into text, emote, mention and cheer fragments),
    // spaces tidied: "hi Kappa there" -> "hi there". Other sites' emotes (7TV, BTTV, FFZ) are plain text to twitch, so
    // they stay
    private string TextWithoutEmotes()
    {
        if (!Data.TryGetProperty("message", out var message) || !message.TryGetProperty("fragments", out var fragments)
            || fragments.ValueKind != JsonValueKind.Array)
            return GetString("message", "text") ?? "";

        var kept = fragments.EnumerateArray()
            .Where(f => !(f.TryGetProperty("type", out var type) && type.GetString() == "emote"))
            .Select(f => f.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "");
        return string.Join(" ", string.Concat(kept).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }



    // the parameters every chat trigger gets, before anything the chat blocks add (twitch doesn't say whether it's
    // a chatter's first message this stream, the app keeps track: ChatHistoryModel.TryAddChatter)
    public Dictionary<string, string> ChatParameters(bool isFirstMessage)
    {
        var badges = Data.TryGetProperty("badges", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(b => b.TryGetProperty("set_id", out var id) ? id.GetString() ?? "" : "").Where(b => b != "").ToList()
            : [];

        return new()
        {
            ["user"] = GetString("chatter_user_name") ?? "",
            ["userLogin"] = GetString("chatter_user_login") ?? "",
            ["userId"] = GetString("chatter_user_id") ?? "",
            ["message"] = GetString("message", "text") ?? "",
            ["messageText"] = TextWithoutEmotes(),
            ["messageId"] = GetString("message_id") ?? "",
            // a message sent with a redeem that asks for text has the reward's id, other messages have none
            ["rewardId"] = GetString("channel_points_custom_reward_id") ?? "",
            ["channel"] = GetString("broadcaster_user_name") ?? "",
            ["channelLogin"] = GetString("broadcaster_user_login") ?? "",
            ["channelId"] = GetString("broadcaster_user_id") ?? "",
            // in a shared chat, broadcaster_user_* is always your channel, source_broadcaster_user_* is where it was
            // typed (null when that's your own chat)
            ["fromChannel"] = GetString("source_broadcaster_user_name") ?? GetString("broadcaster_user_name") ?? "",
            ["fromChannelLogin"] = GetString("source_broadcaster_user_login") ?? GetString("broadcaster_user_login") ?? "",
            ["fromChannelId"] = GetString("source_broadcaster_user_id") ?? GetString("broadcaster_user_id") ?? "",
            ["timestamp"] = Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
            ["color"] = GetString("color") ?? "",
            ["badges"] = string.Join(",", badges),
            ["isBroadcaster"] = badges.Contains("broadcaster") ? "true" : "false",
            ["isModerator"] = badges.Contains("moderator") ? "true" : "false",
            ["isVip"] = badges.Contains("vip") ? "true" : "false",
            ["isSubscriber"] = badges.Contains("subscriber") || badges.Contains("founder") ? "true" : "false",
            ["isFirstMessage"] = isFirstMessage ? "true" : "false",
        };
    }
}
