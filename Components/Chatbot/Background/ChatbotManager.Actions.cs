using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Utilities;

namespace StreamAssist.Components.Chatbot.Background;



// the twitch actions blocks ask for (chat, moderation, stream, polls, rewards) and how they run: as the bot or the
// streamer, straight away, except what posts in chat (messages, announcements), which takes turns in the queue. The connection itself is in ChatbotManager.cs
public partial class ChatbotManager
{
    // public api



    // twitch actions: each is done as the bot if it's connected, otherwise as the streamer
    // (or not at all with "chat only as bot" ticked; channel point rewards always as the streamer), and logs why if it
    // fails (false), so the block that asked doesn't have to



    // sends a message to the streamer's channel (a repeat of the last one gets an invisible character so twitch posts it)
    // replyTo: a chat message's id to answer as a threaded reply (null or empty: a plain message)
    // thisChannelOnly: during shared chat only the streamer's own chat sees it (sent with the app token, see TwitchApi),
    // otherwise every channel in the shared chat does
    public Task<bool> TrySendChatMessageAsync(string message, CancellationToken ct = default, string? replyTo = null, bool thisChannelOnly = true) =>
        TryRunActionAsync("send chat message", async (account, channelId, token) =>
        {
            var text = AvoidDuplicate(message, _lastSentMessage);
            var appToken = thisChannelOnly ? await GetAppTokenAsync(account, token) : null;
            try
            {
                await TwitchApi.SendChatMessageAsync(account, channelId, text, token, replyTo, appToken);
            }
            catch (TwitchUnauthorizedException ex) when (appToken != null)
            {
                // the app token was refused, not the account's login: get a fresh one next time
                _appToken = null;
                throw new Exception(ex.Message);
            }
            _lastSentMessage = text;
        }, ct, queued: true);



    // the app's token, kept until shortly before it expires (only chat messages use it, one at a time in the queue)
    private async Task<string> GetAppTokenAsync(TwitchSession session, CancellationToken ct)
    {
        if (_appToken is { } kept && kept.ExpiresAt > DateTime.UtcNow) return kept.Token;

        var (appToken, expiresIn) = await TwitchApi.GetAppTokenAsync(session.ClientId, session.ClientSecret, ct);
        _appToken = (appToken, DateTime.UtcNow.AddSeconds(expiresIn - 300));
        return appToken;
    }



    // the message, or the message + DuplicateSuffix if it's the same as what was last sent, so repeats alternate
    // (yo, yo + suffix, yo, ...) and each one differs from the one before it
    public static string AvoidDuplicate(string message, string? lastSent) =>
        lastSent != null && message.Trim() == lastSent.Trim() ? message + DuplicateSuffix : message;



    // user is a login name (an @ in front is fine), the account doing it has to be a moderator
    // (their messages are marked deleted in the chat history, as twitch removes them from chat)
    public async Task<bool> TryTimeOutUserAsync(string user, int seconds, string reason, CancellationToken ct = default) =>
        Removed(await TryRunActionAsync($"time out '{user}'", async (account, channelId, token) =>
            await TwitchApi.BanUserAsync(account, channelId, await FindUserIdAsync(account, user, token), seconds, reason, token), ct), user);



    public async Task<bool> TryBanUserAsync(string user, string reason, CancellationToken ct = default) =>
        Removed(await TryRunActionAsync($"ban '{user}'", async (account, channelId, token) =>
            await TwitchApi.BanUserAsync(account, channelId, await FindUserIdAsync(account, user, token), null, reason, token), ct), user);



    // messageId is the chat message's id, e.g. the {messageId} parameter of a chat command (marked deleted in the chat history)
    public async Task<bool> TryDeleteChatMessageAsync(string messageId, CancellationToken ct = default)
    {
        var ok = await TryRunActionAsync("delete chat message", (account, channelId, token) =>
            TwitchApi.DeleteChatMessageAsync(account, channelId, messageId, token), ct);
        if (ok) UiThread.Post(() => _model.ChatHistory.MarkDeleted(messageId.Trim()));
        return ok;
    }



    // a timeout or ban went through: the user's messages are marked deleted in the chat history
    private bool Removed(bool ok, string user)
    {
        if (ok) UiThread.Post(() => _model.ChatHistory.MarkUserRemoved(user));
        return ok;
    }



    // more moderation, as the bot if it's connected (it has to be a moderator), otherwise the streamer (see ChatOnlyAsBot)



    public Task<bool> TryUnbanUserAsync(string user, CancellationToken ct = default) =>
        TryRunActionAsync($"unban '{user}'", async (account, channelId, token) =>
            await TwitchApi.UnbanUserAsync(account, channelId, await FindUserIdAsync(account, user, token), token), ct);



    // the coloured chat banner, color from TwitchInfos.AnnouncementColors
    public Task<bool> TrySendAnnouncementAsync(string message, string color, CancellationToken ct = default) =>
        TryRunActionAsync("send announcement", (account, channelId, token) =>
            TwitchApi.SendAnnouncementAsync(account, channelId, message, color.ToLowerInvariant(), token), ct, queued: true);



    // a chat mode from TwitchInfos.ChatModes on (true), off (false) or toggled (null); duration is seconds for slow
    // mode, minutes followed for followers only (null keeps twitch's current / default)
    public Task<bool> TrySetChatModeAsync(string mode, bool? on, int? duration, CancellationToken ct = default) =>
        TryRunActionAsync($"set {mode.ToLowerInvariant()}", async (account, channelId, token) =>
        {
            var (key, durationKey) = mode switch
            {
                "Slow Mode" => ("slow_mode", "slow_mode_wait_time"),
                "Followers Only" => ("follower_mode", "follower_mode_duration"),
                "Subscribers Only" => ("subscriber_mode", null),
                "Emote Only" => ("emote_mode", null),
                "Unique Chat" => ("unique_chat_mode", (string?)null),
                _ => throw new Exception($"unknown chat mode '{mode}'"),
            };

            var turnOn = on ?? !(await TwitchApi.GetChatSettingsAsync(account, channelId, token)).GetProperty(key).GetBoolean();
            var changes = new JsonObject { [key] = turnOn };
            if (turnOn && durationKey != null && duration is { } value) changes[durationKey] = value;

            await TwitchApi.UpdateChatSettingsAsync(account, channelId, changes, token);
        }, ct);



    // the channel and stream: always as the streamer



    // shown to viewers as "go follow x" (only while live, twitch limits how often)
    public Task<bool> TryShoutoutAsync(string user, CancellationToken ct = default) =>
        TryRunActionAsync($"shout out '{user}'", async (account, channelId, token) =>
            await TwitchApi.ShoutoutAsync(account, channelId, await FindUserIdAsync(account, user, token), token), ct, asStreamer: true);



    // setting is "Title" or "Category" (a category's name, the closest match if it isn't exact)
    public Task<bool> TrySetStreamInfoAsync(string setting, string value, CancellationToken ct = default) =>
        TryRunActionAsync($"set stream {setting.ToLowerInvariant()}", async (account, channelId, token) =>
        {
            var changes = setting switch
            {
                "Title" => new JsonObject { ["title"] = value },
                "Category" => new JsonObject { ["game_id"] = await TwitchApi.FindCategoryIdAsync(account, value, token) ?? throw new Exception($"no category '{value}'") },
                _ => throw new Exception($"unknown setting '{setting}'"),
            };
            await TwitchApi.UpdateChannelAsync(account, channelId, changes, token);
        }, ct, asStreamer: true);



    // a channel's title and category: the streamer's (user null), or another user's (what their channel is set to)
    public Task<(bool Ok, StreamAssist.Scripting.TwitchChannel? Value)> TryGetChannelAsync(string? user, CancellationToken ct = default) =>
        TryRunActionAsync<StreamAssist.Scripting.TwitchChannel>(user == null ? "read stream info" : $"read channel of '{user}'", async (account, channelId, token) =>
        {
            var id = user == null ? channelId : await FindUserIdAsync(account, user, token);
            var channel = await TwitchApi.GetChannelAsync(account, id, token);
            return new(channel.GetProperty("title").GetString() ?? "", channel.GetProperty("game_name").GetString() ?? "");
        }, ct, asStreamer: true);



    // the streamer's stream while live, Value null while offline
    public Task<(bool Ok, StreamAssist.Scripting.TwitchLiveStream? Value)> TryGetLiveStreamAsync(CancellationToken ct = default) =>
        TryRunActionAsync<StreamAssist.Scripting.TwitchLiveStream?>("read stream", async (account, channelId, token) =>
        {
            var stream = await TwitchApi.GetStreamAsync(account, channelId, token);
            return stream == null ? null
                : new(stream.Value.GetProperty("viewer_count").GetInt32(), stream.Value.GetProperty("started_at").GetDateTime().ToUniversalTime());
        }, ct, asStreamer: true);



    public Task<(bool Ok, int Value)> TryGetFollowerCountAsync(CancellationToken ct = default) =>
        TryRunActionAsync<int>("read follower count", (account, channelId, token) => TwitchApi.GetFollowerCountAsync(account, channelId, token), ct, asStreamer: true);



    // when a user (login name) followed the streamer, Value null if they don't
    public Task<(bool Ok, DateTime? Value)> TryGetFollowedAtAsync(string user, CancellationToken ct = default) =>
        TryRunActionAsync<DateTime?>($"read if '{user}' follows", async (account, channelId, token) =>
        {
            var follow = await TwitchApi.GetFollowAsync(account, channelId, await FindUserIdAsync(account, user, token), token);
            return follow?.GetProperty("followed_at").GetDateTime().ToUniversalTime();
        }, ct, asStreamer: true);



    // a twitch account by login name, Value null if there's none
    public Task<(bool Ok, StreamAssist.Scripting.TwitchUser? Value)> TryGetUserAsync(string user, CancellationToken ct = default) =>
        TryRunActionAsync<StreamAssist.Scripting.TwitchUser?>($"read twitch user '{user}'", async (account, channelId, token) =>
        {
            var login = user.Trim().TrimStart('@').ToLowerInvariant();
            if (login == "") throw new Exception("no user given");
            var found = await TwitchApi.GetUserInfoAsync(account, login, token);
            if (found == null) return null;

            return new(found.Value.GetProperty("id").GetString() ?? "", found.Value.GetProperty("login").GetString() ?? login,
                found.Value.GetProperty("display_name").GetString() ?? "", found.Value.GetProperty("created_at").GetDateTime().ToUniversalTime(),
                found.Value.GetProperty("description").GetString() ?? "",
                found.Value.TryGetProperty("profile_image_url", out var picture) ? picture.GetString() ?? "" : "");
        }, ct);



    // another channel's clips (only read: its most viewed 100), as the streamer; an unknown channel is an error
    public Task<(bool Ok, List<StreamAssist.Scripting.TwitchClip>? Value)> TryGetClipsAsync(string channel, CancellationToken ct = default) =>
        TryRunActionAsync<List<StreamAssist.Scripting.TwitchClip>>($"read twitch clips of '{channel}'", async (account, channelId, token) =>
        {
            var login = channel.Trim().TrimStart('@').ToLowerInvariant();
            var user = await TwitchApi.GetUserAsync(account, login, token) ?? throw new Exception($"there's no twitch user '{login}'");
            return await TwitchApi.GetClipsAsync(account, user.Id, token);
        }, ct, asStreamer: true);



    // one clip by its id (any channel's), as the streamer; no such clip is an error
    public Task<(bool Ok, StreamAssist.Scripting.TwitchClip? Value)> TryGetClipAsync(string clipId, CancellationToken ct = default) =>
        TryRunActionAsync<StreamAssist.Scripting.TwitchClip>($"read twitch clip '{clipId}'", async (account, _, token) =>
            await TwitchApi.GetClipAsync(account, clipId, token) ?? throw new Exception("there's no such clip"), ct, asStreamer: true);



    // a clip of the last ~30 seconds (only while live), its link
    public Task<(bool Ok, string? Value)> TryCreateClipAsync(CancellationToken ct = default) =>
        TryRunActionAsync<string>("create clip", (account, channelId, token) =>
            TwitchApi.CreateClipAsync(account, channelId, token), ct, asStreamer: true);



    public Task<bool> TryCreateMarkerAsync(string description, CancellationToken ct = default) =>
        TryRunActionAsync("create stream marker", (account, channelId, token) =>
            TwitchApi.CreateMarkerAsync(account, channelId, description, token), ct, asStreamer: true);



    public Task<bool> TryRunAdAsync(int seconds, CancellationToken ct = default) =>
        TryRunActionAsync("run ad", (account, channelId, token) =>
            TwitchApi.StartCommercialAsync(account, channelId, seconds, token), ct, asStreamer: true);



    // polls, predictions, VIPs and moderators: always as the streamer (only the broadcaster can)



    public Task<bool> TryStartPollAsync(string title, IReadOnlyList<string> choices, int seconds, CancellationToken ct = default) =>
        TryRunActionAsync("start poll", (account, channelId, token) =>
            TwitchApi.StartPollAsync(account, channelId, title, choices, seconds, token), ct, asStreamer: true);



    // showResults false hides the results when it ends
    public Task<bool> TryEndPollAsync(bool showResults, CancellationToken ct = default) =>
        TryRunActionAsync("end poll", async (account, channelId, token) =>
        {
            var id = await TwitchApi.GetActivePollIdAsync(account, channelId, token) ?? throw new Exception("no poll is running");
            await TwitchApi.EndPollAsync(account, channelId, id, showResults ? "TERMINATED" : "ARCHIVED", token);
        }, ct, asStreamer: true);



    public Task<bool> TryStartPredictionAsync(string title, IReadOnlyList<string> outcomes, int seconds, CancellationToken ct = default) =>
        TryRunActionAsync("start prediction", (account, channelId, token) =>
            TwitchApi.StartPredictionAsync(account, channelId, title, outcomes, seconds, token), ct, asStreamer: true);



    // change is Lock, Resolve (winner = an outcome's title, case ignored) or Cancel
    public Task<bool> TryEndPredictionAsync(string change, string winner, CancellationToken ct = default) =>
        TryRunActionAsync($"{change.ToLowerInvariant()} prediction", async (account, channelId, token) =>
        {
            var prediction = await TwitchApi.GetCurrentPredictionAsync(account, channelId, token) ?? throw new Exception("no prediction is open");
            var id = prediction.GetProperty("id").GetString()!;

            string? winnerId = null;
            if (change == "Resolve")
            {
                var outcome = prediction.GetProperty("outcomes").EnumerateArray()
                    .FirstOrDefault(o => string.Equals(o.GetProperty("title").GetString()?.Trim(), winner.Trim(), StringComparison.OrdinalIgnoreCase));
                if (outcome.ValueKind == JsonValueKind.Undefined) throw new Exception($"no outcome '{winner}'");
                winnerId = outcome.GetProperty("id").GetString();
            }

            var status = change switch { "Lock" => "LOCKED", "Resolve" => "RESOLVED", _ => "CANCELED" };
            await TwitchApi.EndPredictionAsync(account, channelId, id, status, winnerId, token);
        }, ct, asStreamer: true);



    public Task<bool> TrySetVipAsync(string user, bool add, CancellationToken ct = default) =>
        TryRunActionAsync($"{(add ? "add" : "remove")} vip '{user}'", async (account, channelId, token) =>
            await TwitchApi.SetVipAsync(account, channelId, await FindUserIdAsync(account, user, token), add, token), ct, asStreamer: true);



    public Task<bool> TrySetModeratorAsync(string user, bool add, CancellationToken ct = default) =>
        TryRunActionAsync($"{(add ? "add" : "remove")} moderator '{user}'", async (account, channelId, token) =>
            await TwitchApi.SetModeratorAsync(account, channelId, await FindUserIdAsync(account, user, token), add, token), ct, asStreamer: true);



    // channel point rewards: always done as the streamer (only the broadcaster can manage their rewards, so the bot never
    // needs that permission). A reward is found by its id or its title (case ignored)



    // a reward with every setting, e.g. "Hydrate"
    public Task<(bool Ok, StreamAssist.Scripting.TwitchReward? Value)> TryGetRewardAsync(string reward, CancellationToken ct = default) =>
        TryRunActionAsync<StreamAssist.Scripting.TwitchReward>($"read reward '{reward}'", async (account, channelId, token) =>
            RewardSettings.Read(await FindRewardAsync(account, channelId, reward, token)), ct, asStreamer: true);



    // changes the settings that are set in changes. Only works on rewards this app created
    public Task<bool> TryUpdateRewardAsync(string reward, StreamAssist.Scripting.RewardChanges changes, CancellationToken ct = default) =>
        TryRunActionAsync($"change reward '{reward}'", async (account, channelId, token) =>
        {
            var found = await FindRewardAsync(account, channelId, reward, token);
            try
            {
                await TwitchApi.UpdateCustomRewardAsync(account, channelId, found.GetProperty("id").GetString()!, RewardSettings.Write(changes), token);
            }
            catch (Exception ex) when (ex.Message.StartsWith("403"))
            {
                throw new Exception("it was made outside StreamAssist, and twitch only lets the app that created a reward change it (create it with New redeem in the Events tab)");
            }
        }, ct, asStreamer: true);



    public Task<bool> TryCreateRewardAsync(NewReward reward, CancellationToken ct = default) =>
        TryRunActionAsync($"create reward '{reward.Title}'", (account, channelId, token) =>
        {
            var body = new JsonObject
            {
                ["title"] = reward.Title,
                ["cost"] = reward.Cost,
                ["prompt"] = reward.Prompt,
                ["is_user_input_required"] = reward.UserInputRequired,
            };
            return TwitchApi.CreateCustomRewardAsync(account, channelId, body, token);
        }, ct, asStreamer: true);



    // actions



    // queued: it posts in chat, so it waits its turn (the connection is checked when its turn comes, it may have changed
    // while it waited); everything else runs straight away
    private async Task<bool> TryRunActionAsync(string what, Func<TwitchSession, string, CancellationToken, Task> action, CancellationToken ct,
        bool asStreamer = false, bool queued = false)
    {
        var result = await TryRunActionAsync<bool>(what, async (account, channelId, token) =>
        {
            await action(account, channelId, token);
            return true;
        }, ct, asStreamer, queued);
        return result.Ok;
    }



    // the same for actions that give something back (e.g. reading a reward), Value is default when it failed
    // done as the bot if it's connected (or must be, see ChatOnlyAsBot), unless asStreamer (things only the broadcaster can do)
    private async Task<(bool Ok, T? Value)> TryRunActionAsync<T>(string what, Func<TwitchSession, string, CancellationToken, Task<T>> action,
        CancellationToken ct, bool asStreamer = false, bool queued = false)
    {
        return queued ? await _actions.RunAsync(RunAsync, ct) : await RunAsync();

        async Task<(bool, T?)> RunAsync()
        {
            var streamer = _streamer;
            if (streamer == null)
            {
                AppLog.WriteError($"can't {what}, twitch not connected");
                return (false, default);
            }

            // as the bot while it's connected; with "chat only as bot" ticked never as the streamer, failing without the bot
            var bot = _bot;
            var useBot = !asStreamer && (bot != null || _model.ChatOnlyAsBot);
            if (useBot && bot == null)
            {
                AppLog.WriteError($"can't {what}, bot not connected");
                return (false, default);
            }

            var account = useBot ? TwitchAccount.Bot : TwitchAccount.Streamer;
            var session = useBot ? bot! : streamer;

            try
            {
                return (true, await action(session, streamer.UserId, ct));
            }
            catch (TwitchUnauthorizedException)
            {
                // no refresh or retry here (only startup, Connect / Retry and the background check do that), so a
                // refused login shows up: that account counts as disconnected and the action fails
                OnLoginRefused(account, session, what);
                return (false, default);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.WriteError($"can't {what} ({ex.Message})");
                return (false, default);
            }
        }
    }



    // lookups



    // a reward on the channel by its id or its title (case and surrounding spaces ignored)
    private static async Task<JsonElement> FindRewardAsync(TwitchSession account, string channelId, string reward, CancellationToken ct)
    {
        var name = reward.Trim();
        if (name == "") throw new Exception("no reward given");

        var rewards = await TwitchApi.GetCustomRewardsAsync(account, channelId, ct);
        foreach (var found in rewards)
            if (found.GetProperty("id").GetString() == name) return found;
        foreach (var found in rewards)
            if (string.Equals(found.GetProperty("title").GetString()?.Trim(), name, StringComparison.OrdinalIgnoreCase)) return found;

        throw new Exception($"there's no reward '{name}' on the channel");
    }



    private static async Task<string> FindUserIdAsync(TwitchSession account, string user, CancellationToken ct)
    {
        var login = user.Trim().TrimStart('@').ToLowerInvariant();
        if (login == "") throw new Exception("no user given");

        var found = await TwitchApi.GetUserAsync(account, login, ct);
        return found?.Id ?? throw new Exception($"there's no twitch user '{login}'");
    }
}
