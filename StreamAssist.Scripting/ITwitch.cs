using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// Your Twitch channel. Chat messages wait their turn (two per second, shared with the blocks); requests are done as the bot if it's
/// connected and otherwise as you (unless Chat only as bot is ticked), except the ones only the broadcaster can do,
/// which are always done as you. Users are login names (an @ in front is fine). A request that fails is logged and
/// throws a <see cref="StreamAssistException"/>.
/// </summary>
public interface ITwitch
{
    // connection



    /// <summary>Whether your (the streamer's) account is connected (the Connections tab).</summary>
    bool IsConnected { get; }

    /// <summary>Whether the bot account is connected.</summary>
    bool IsBotConnected { get; }

    /// <summary>Your account's login name ("" until it's connected).</summary>
    string StreamerLogin { get; }

    /// <summary>The bot account's login name ("" until it's connected).</summary>
    string BotLogin { get; }



    // chat



    /// <summary>
    /// Sends a chat message. <paramref name="reply"/> answers the chat message that started this run as a threaded
    /// reply (a plain message when no chat message started it). During a shared chat, <paramref name="sharedChat"/>
    /// keeps it in your chat or sends it to every channel's.
    /// </summary>
    Task SendMessageAsync(string message, bool reply = true, SharedChat sharedChat = SharedChat.ThisChannelOnly);

    /// <summary>Sends a highlighted announcement (the bot or you has to be a moderator).</summary>
    Task SendAnnouncementAsync(string message, AnnouncementColor color = AnnouncementColor.Primary);

    /// <summary>Deletes a chat message by its id, e.g. <c>Parameters["messageId"]</c> (the bot or you has to be a moderator).</summary>
    Task DeleteMessageAsync(string messageId);

    /// <summary>The last 100 chat messages since the app started, oldest first (ones the app removed are kept, <see cref="ChatMessage.IsDeleted"/>).</summary>
    IReadOnlyList<ChatMessage> RecentMessages { get; }

    /// <summary>
    /// Every chat message from now on, as it arrives (after the chat tree and the Chat Message event have had it), until
    /// the run ends, e.g. <c>await foreach (var message in Twitch.ChatMessagesAsync()) { ... }</c>. Messages that arrive
    /// while the loop is busy wait their turn (up to 500). Waiting for one doesn't count toward the loop limit.
    /// </summary>
    IAsyncEnumerable<ChatMessage> ChatMessagesAsync();

    /// <summary>The chat cursor: a message picked in recent chat by moving through it (e.g. from keys), shown on the
    /// built-in Chat Cursor dock, for acting on that message or its chatter.</summary>
    IChatCursor ChatCursor { get; }



    // moderation



    /// <summary>Times a user out for 1 to 1209600 seconds (two weeks).</summary>
    Task TimeOutAsync(string user, int seconds, string reason = "");

    /// <summary>Bans a user.</summary>
    Task BanAsync(string user, string reason = "");

    /// <summary>Unbans a user, or ends their timeout.</summary>
    Task UnbanAsync(string user);

    /// <summary>
    /// Turns a chat mode on or off. <paramref name="duration"/> is seconds between messages for slow mode (3 to 120),
    /// minutes followed for followers only; null keeps Twitch's current one.
    /// </summary>
    Task SetChatModeAsync(ChatMode mode, Switch change, int? duration = null);

    /// <summary>Makes a user a VIP, or removes it (done as you).</summary>
    Task SetVipAsync(string user, bool isVip);

    /// <summary>Makes a user a moderator, or removes it (done as you).</summary>
    Task SetModeratorAsync(string user, bool isModerator);

    /// <summary>Gives a channel a shoutout (only while live, Twitch limits how often; done as you).</summary>
    Task ShoutoutAsync(string user);



    // channel and stream (done as you)



    /// <summary>A channel's title and category: yours, or another user's (what they last streamed).</summary>
    Task<TwitchChannel> GetChannelAsync(string? user = null);

    /// <summary>Your stream while you're live, null while you're offline.</summary>
    Task<TwitchLiveStream?> GetLiveStreamAsync();

    /// <summary>How many followers your channel has.</summary>
    Task<int> GetFollowerCountAsync();

    /// <summary>When a user followed you, null if they don't.</summary>
    Task<DateTime?> GetFollowedAtAsync(string user);

    /// <summary>A Twitch account, null if there's none with that login.</summary>
    Task<TwitchUser?> GetUserAsync(string user);

    /// <summary>Changes your stream title.</summary>
    Task SetTitleAsync(string title);

    /// <summary>Changes your category by its name (the closest match if it isn't exact), e.g. "Just Chatting".</summary>
    Task SetCategoryAsync(string category);

    /// <summary>Clips the last ~30 seconds (only while live) and gives its link.</summary>
    Task<string> CreateClipAsync();

    /// <summary>A channel's most viewed clips (up to 100).</summary>
    Task<IReadOnlyList<TwitchClip>> GetClipsAsync(string channel);

    /// <summary>Marks this moment of the stream for the VOD (only while live).</summary>
    Task CreateMarkerAsync(string description = "");

    /// <summary>Starts an ad break of 30 to 180 seconds (affiliates and partners only).</summary>
    Task RunAdAsync(int seconds);



    // polls and predictions (done as you)



    /// <summary>Starts a poll with 2 to 5 choices, running 15 to 1800 seconds.</summary>
    Task StartPollAsync(string title, IEnumerable<string> choices, int seconds);

    /// <summary>Ends the running poll, showing its results or hiding them.</summary>
    Task EndPollAsync(bool showResults = true);

    /// <summary>Starts a prediction with 2 to 10 outcomes, open for 30 to 1800 seconds.</summary>
    Task StartPredictionAsync(string title, IEnumerable<string> outcomes, int seconds);

    /// <summary>Locks the open prediction (no more predicting).</summary>
    Task LockPredictionAsync();

    /// <summary>Resolves the prediction: the outcome with this title (case ignored) wins and points are paid out.</summary>
    Task ResolvePredictionAsync(string winner);

    /// <summary>Cancels the prediction, points go back.</summary>
    Task CancelPredictionAsync();



    // channel point rewards (done as you)



    /// <summary>A channel point reward by its title (case ignored) or id, e.g. <c>Parameters["reward"]</c> in a redeem.</summary>
    Task<TwitchReward> GetRewardAsync(string reward);

    /// <summary>
    /// Changes a reward's settings (only the ones set in <paramref name="changes"/>). Twitch only lets the app that
    /// created a reward change it: create it with New redeem in the Events tab.
    /// </summary>
    Task UpdateRewardAsync(string reward, RewardChanges changes);
}



/// <summary>Where a chat message goes during a shared chat (outside one, it's just your chat either way).</summary>
public enum SharedChat
{
    /// <summary>Only your own chat sees it.</summary>
    ThisChannelOnly,

    /// <summary>Every channel in the shared chat sees it.</summary>
    AllChannels,
}



/// <summary>An announcement's colour.</summary>
public enum AnnouncementColor { Primary, Blue, Green, Orange, Purple }



/// <summary>A chat setting that can be on or off.</summary>
public enum ChatMode { SlowMode, FollowersOnly, SubscribersOnly, EmoteOnly, UniqueChat }



/// <summary>A chat message the app saw, with the same parameters a chat command gets.</summary>
public sealed record ChatMessage(IReadOnlyDictionary<string, string> Parameters)
{
    /// <summary>The message's id.</summary>
    public string Id => Get("messageId");

    /// <summary>The chatter's display name.</summary>
    public string User => Get("user");

    /// <summary>The chatter's login name.</summary>
    public string UserLogin => Get("userLogin");

    /// <summary>The chatter's twitch id.</summary>
    public string UserId => Get("userId");

    /// <summary>The whole message.</summary>
    public string Text => Get("message");

    /// <summary>The message without its Twitch emotes (other sites' emotes, e.g. 7TV, stay).</summary>
    public string TextWithoutEmotes => Get("messageText");

    /// <summary>The reward's id if it was sent with a redeem that asks for text, "" if not.</summary>
    public string RewardId => Get("rewardId");

    /// <summary>Whether it was typed in your own chat (not another channel's in a shared chat).</summary>
    public bool IsFromThisChannel => Get("fromChannelId") == Get("channelId");

    /// <summary>Whether it was the chatter's first message this stream (since it went live, or since the app started).</summary>
    public bool IsFirstMessage => Get("isFirstMessage") == "true";

    /// <summary>Whether the app removed it: deleted it, or timed out or banned its chatter (other mods' removals aren't seen).</summary>
    public bool IsDeleted { get; init; }

    private string Get(string name) => Parameters.TryGetValue(name, out var value) ? value : "";
}



/// <summary>A channel's title and category (what it's set to, live or not).</summary>
public sealed record TwitchChannel(string Title, string Category);



/// <summary>A stream that's live right now.</summary>
public sealed record TwitchLiveStream(int Viewers, DateTime StartedAt)
{
    /// <summary>How long it has been live.</summary>
    public TimeSpan Uptime => DateTime.UtcNow - StartedAt.ToUniversalTime();
}



/// <summary>A Twitch account. ProfileImageUrl is their profile picture (a link to Twitch's copy, 300 × 300; "" if
/// Twitch didn't give one).</summary>
public sealed record TwitchUser(string Id, string Login, string DisplayName, DateTime CreatedAt, string Description, string ProfileImageUrl);



/// <summary>One of a channel's clips.</summary>
public sealed record TwitchClip(string Id, string Url, string Title, string Channel, double Seconds, string Thumbnail, int Views);



/// <summary>A channel point reward. The limits are 0 when they're off.</summary>
public sealed record TwitchReward(
    string Id,
    string Title,
    int Cost,
    string Prompt,
    bool IsEnabled,
    bool IsPaused,
    bool IsUserInputRequired,
    bool SkipsRequestQueue,
    int CooldownSeconds,
    int MaxPerStream,
    int MaxPerViewerPerStream,
    string BackgroundColor);



/// <summary>Changes to a reward: only the ones that aren't null are changed. A limit of 0 turns it off.</summary>
public sealed class RewardChanges
{
    public string? Title { get; init; }
    public int? Cost { get; init; }
    public string? Prompt { get; init; }
    public bool? IsEnabled { get; init; }
    public bool? IsPaused { get; init; }
    public bool? IsUserInputRequired { get; init; }
    public bool? SkipsRequestQueue { get; init; }
    public int? CooldownSeconds { get; init; }
    public int? MaxPerStream { get; init; }
    public int? MaxPerViewerPerStream { get; init; }
    public string? BackgroundColor { get; init; }
}



/// <summary>
/// A cursor on recent chat (<see cref="ITwitch.RecentMessages"/>), shown on the built-in Chat Cursor dock. At the newest
/// message it follows chat; moved back, it stays on its message as chat goes on. Your own messages and ones the app
/// removed are skipped. Moving it is all it does: what to do with <see cref="Selected"/> (delete it, time out its chatter,
/// shout them out, ...) is up to the script.
/// </summary>
public interface IChatCursor
{
    /// <summary>The message it's on, null if there are no messages yet.</summary>
    ChatMessage? Selected { get; }

    /// <summary>How many messages back from the newest it is (0: following chat).</summary>
    int Back { get; }

    /// <summary>One message older.</summary>
    void Older();

    /// <summary>One message newer (the newest: following chat again).</summary>
    void Newer();

    /// <summary>The newest message of the chatter who talked before this one's did (each chatter once, however much they said).</summary>
    void OlderUser();

    /// <summary>The newest message of the chatter who talked after this one's did (the newest chatter: following chat).</summary>
    void NewerUser();

    /// <summary>Back to the newest message, following chat.</summary>
    void Follow();

    /// <summary>A line shown on the dock under the message until the cursor moves, e.g. "Ban them? Press again"; "" clears it.</summary>
    void ShowNote(string note);
}
