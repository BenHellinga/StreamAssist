using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StreamAssist.Components.Chatbot.Background;



// thrown when twitch says the token isn't valid any more (expired or revoked)
public class TwitchUnauthorizedException(string message) : Exception(message);



// thin wrapper around the twitch http endpoints the chatbot uses
// (id.twitch.tv for logging in, api.twitch.tv/helix for everything else)
public static class TwitchApi
{
    private const string AuthUrl = "https://id.twitch.tv/oauth2";
    private const string HelixUrl = "https://api.twitch.tv/helix";

    private static readonly HttpClient Http = new();



    // device code login: step 1, ask twitch for a code the user types in at twitch.tv/activate
    public static async Task<JsonElement> StartDeviceLoginAsync(string clientId, IEnumerable<string> scopes, CancellationToken ct)
    {
        return await PostFormAsync($"{AuthUrl}/device", new()
        {
            ["client_id"] = clientId,
            ["scopes"] = string.Join(' ', scopes),
        }, ct) ?? throw new Exception("Twitch didn't return a login code (is the client id right?)");
    }



    // device code login: step 2, returns the token once the user has entered the code, null while still waiting
    public static async Task<JsonElement?> PollDeviceLoginAsync(string clientId, string clientSecret, string deviceCode, IEnumerable<string> scopes, CancellationToken ct)
    {
        using var response = await Http.PostAsync($"{AuthUrl}/token", new FormUrlEncodedContent(WithSecret(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scopes"] = string.Join(' ', scopes),
            ["device_code"] = deviceCode,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
        }, clientSecret)), ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return JsonDocument.Parse(body).RootElement.Clone();
        if (body.Contains("authorization_pending")) return null;

        throw new Exception($"Twitch login failed: {ReadMessage(body)}");
    }



    // swaps a refresh token for a new access token (confidential apps also send their secret)
    public static async Task<JsonElement> RefreshAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct)
    {
        using var response = await Http.PostAsync($"{AuthUrl}/token", new FormUrlEncodedContent(WithSecret(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token",
        }, clientSecret)), ct);

        var body = await response.Content.ReadAsStringAsync(ct);

        // twitch refused the refresh token (the login is gone), anything else (e.g. twitch being down) is worth trying again later
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new TwitchUnauthorizedException($"Couldn't refresh the Twitch login: {ReadMessage(body)}");
        if (!response.IsSuccessStatusCode) throw new Exception($"Couldn't refresh the Twitch login: {(int)response.StatusCode} {ReadMessage(body)}");

        return JsonDocument.Parse(body).RootElement.Clone();
    }



    // an app access token (the app's own, no user, client credentials), returns (token, seconds until it expires).
    // Chat sent with one can stay in the streamer's channel during shared chat (see SendChatMessageAsync)
    public static async Task<(string Token, int ExpiresIn)> GetAppTokenAsync(string clientId, string clientSecret, CancellationToken ct)
    {
        var result = await PostFormAsync($"{AuthUrl}/token", WithSecret(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["grant_type"] = "client_credentials",
        }, clientSecret), ct) ?? throw new Exception("twitch didn't return an app token");

        return (result.GetProperty("access_token").GetString() ?? "", result.GetProperty("expires_in").GetInt32());
    }



    // checks a token, returns its login/user_id/scopes, or null if it's no longer valid
    public static async Task<JsonElement?> ValidateAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{AuthUrl}/validate");
        request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", accessToken);

        using var response = await Http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return null;

        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new Exception($"Couldn't check the Twitch login: {ReadMessage(body)}");

        return JsonDocument.Parse(body).RootElement.Clone();
    }



    // looks up a channel by its login name, returns (id, display name) or null if it doesn't exist
    public static async Task<(string Id, string DisplayName)?> GetUserAsync(TwitchSession session, string login, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"users?login={Uri.EscapeDataString(login)}", null, ct);
        var data = result.GetProperty("data");
        if (data.GetArrayLength() == 0) return null;

        var user = data[0];
        return (user.GetProperty("id").GetString()!, user.GetProperty("display_name").GetString()!);
    }



    // asks twitch to send one kind of event over our websocket session
    public static async Task SubscribeAsync(TwitchSession session, string sessionId, string type, string version, Dictionary<string, string> condition, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["type"] = type,
            ["version"] = version,
            ["condition"] = JsonSerializer.SerializeToNode(condition),
            ["transport"] = new JsonObject { ["method"] = "websocket", ["session_id"] = sessionId },
        };

        await HelixAsync(session, HttpMethod.Post, "eventsub/subscriptions", body, ct);
    }



    // sends a chat message as the logged in account, throws if twitch accepted it but didn't post it (e.g. automod)
    // replyTo: a chat message's id to answer as a threaded reply, null for a plain message
    // appToken: send it with the app's token instead of the account's, only into broadcasterId's channel during shared
    // chat (twitch only allows for_source_only with an app token; the account needs user:bot, the channel channel:bot
    // unless the account is its broadcaster or a moderator). Null: the account's own token, every shared chat sees it
    public static async Task SendChatMessageAsync(TwitchSession session, string broadcasterId, string message, CancellationToken ct,
        string? replyTo = null, string? appToken = null)
    {
        var body = new JsonObject
        {
            ["broadcaster_id"] = broadcasterId,
            ["sender_id"] = session.UserId,
            ["message"] = message,
        };
        if (!string.IsNullOrEmpty(replyTo)) body["reply_parent_message_id"] = replyTo;
        if (appToken != null) body["for_source_only"] = true;

        var result = await HelixAsync(appToken == null ? session : session with { AccessToken = appToken }, HttpMethod.Post, "chat/messages", body, ct);

        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("data", out var data) && data.GetArrayLength() > 0
            && data[0].TryGetProperty("is_sent", out var isSent) && !isSent.GetBoolean())
        {
            var reason = data[0].TryGetProperty("drop_reason", out var drop) && drop.ValueKind == JsonValueKind.Object
                && drop.TryGetProperty("message", out var dropMessage) ? dropMessage.GetString() : null;
            throw new Exception($"twitch didn't post it ({reason ?? "no reason given"})");
        }
    }



    // bans a user, or times them out for this many seconds, as the logged in account (it has to be a moderator)
    public static async Task BanUserAsync(TwitchSession session, string broadcasterId, string userId, int? timeoutSeconds, string reason, CancellationToken ct)
    {
        var data = new JsonObject { ["user_id"] = userId };
        if (timeoutSeconds is { } seconds) data["duration"] = seconds;
        if (!string.IsNullOrWhiteSpace(reason)) data["reason"] = reason;

        var path = $"moderation/bans?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&moderator_id={Uri.EscapeDataString(session.UserId)}";
        await HelixAsync(session, HttpMethod.Post, path, new JsonObject { ["data"] = data }, ct);
    }



    // deletes one chat message by its id, as the logged in account (it has to be a moderator)
    public static async Task DeleteChatMessageAsync(TwitchSession session, string broadcasterId, string messageId, CancellationToken ct)
    {
        var path = $"moderation/chat?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&moderator_id={Uri.EscapeDataString(session.UserId)}"
            + $"&message_id={Uri.EscapeDataString(messageId)}";
        await HelixAsync(session, HttpMethod.Delete, path, null, ct);
    }



    // every channel point reward on the channel (as the broadcaster), each one twitch's reward json
    public static async Task<List<JsonElement>> GetCustomRewardsAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}", null, ct);
        return result.GetProperty("data").EnumerateArray().ToList();
    }



    // changes some of a reward's settings (only rewards this app created)
    public static async Task UpdateCustomRewardAsync(TwitchSession session, string broadcasterId, string rewardId, JsonObject changes, CancellationToken ct)
    {
        var path = $"channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&id={Uri.EscapeDataString(rewardId)}";
        await HelixAsync(session, HttpMethod.Patch, path, changes, ct);
    }



    // creates a reward owned by this app (so the app can change it later)
    public static async Task CreateCustomRewardAsync(TwitchSession session, string broadcasterId, JsonObject reward, CancellationToken ct)
    {
        var path = $"channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}";
        await HelixAsync(session, HttpMethod.Post, path, reward, ct);
    }



    // moderation and chat (as a moderator: the bot if it's one, or the streamer)



    public static async Task UnbanUserAsync(TwitchSession session, string broadcasterId, string userId, CancellationToken ct)
    {
        var path = $"moderation/bans?broadcaster_id={E(broadcasterId)}&moderator_id={E(session.UserId)}&user_id={E(userId)}";
        await HelixAsync(session, HttpMethod.Delete, path, null, ct);
    }



    // color is primary, blue, green, orange or purple
    public static async Task SendAnnouncementAsync(TwitchSession session, string broadcasterId, string message, string color, CancellationToken ct)
    {
        var path = $"chat/announcements?broadcaster_id={E(broadcasterId)}&moderator_id={E(session.UserId)}";
        await HelixAsync(session, HttpMethod.Post, path, new JsonObject { ["message"] = message, ["color"] = color }, ct);
    }



    public static async Task ShoutoutAsync(TwitchSession session, string broadcasterId, string toUserId, CancellationToken ct)
    {
        var path = $"chat/shoutouts?from_broadcaster_id={E(broadcasterId)}&to_broadcaster_id={E(toUserId)}&moderator_id={E(session.UserId)}";
        await HelixAsync(session, HttpMethod.Post, path, null, ct);
    }



    public static async Task<JsonElement> GetChatSettingsAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"chat/settings?broadcaster_id={E(broadcasterId)}&moderator_id={E(session.UserId)}", null, ct);
        return result.GetProperty("data")[0];
    }



    public static async Task UpdateChatSettingsAsync(TwitchSession session, string broadcasterId, JsonObject changes, CancellationToken ct) =>
        await HelixAsync(session, HttpMethod.Patch, $"chat/settings?broadcaster_id={E(broadcasterId)}&moderator_id={E(session.UserId)}", changes, ct);



    // the channel and stream (as the streamer)



    // title, game_name, ...
    public static async Task<JsonElement> GetChannelAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"channels?broadcaster_id={E(broadcasterId)}", null, ct);
        return result.GetProperty("data")[0];
    }



    // e.g. { "title": "..." } or { "game_id": "..." }
    public static async Task UpdateChannelAsync(TwitchSession session, string broadcasterId, JsonObject changes, CancellationToken ct) =>
        await HelixAsync(session, HttpMethod.Patch, $"channels?broadcaster_id={E(broadcasterId)}", changes, ct);



    // a category's id by its name (exact first, else the closest search result), null if there's none
    public static async Task<string?> FindCategoryIdAsync(TwitchSession session, string name, CancellationToken ct)
    {
        var exact = await HelixAsync(session, HttpMethod.Get, $"games?name={E(name)}", null, ct);
        if (exact.GetProperty("data").GetArrayLength() > 0) return exact.GetProperty("data")[0].GetProperty("id").GetString();

        var search = await HelixAsync(session, HttpMethod.Get, $"search/categories?query={E(name)}&first=1", null, ct);
        return search.GetProperty("data").GetArrayLength() > 0 ? search.GetProperty("data")[0].GetProperty("id").GetString() : null;
    }



    // the live stream (viewer_count, started_at, ...), null while offline
    public static async Task<JsonElement?> GetStreamAsync(TwitchSession session, string userId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"streams?user_id={E(userId)}", null, ct);
        return result.GetProperty("data").GetArrayLength() > 0 ? result.GetProperty("data")[0] : null;
    }



    public static async Task<int> GetFollowerCountAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"channels/followers?broadcaster_id={E(broadcasterId)}&first=1", null, ct);
        return result.GetProperty("total").GetInt32();
    }



    // when a user followed (followed_at), null if they don't
    public static async Task<JsonElement?> GetFollowAsync(TwitchSession session, string broadcasterId, string userId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"channels/followers?broadcaster_id={E(broadcasterId)}&user_id={E(userId)}", null, ct);
        return result.GetProperty("data").GetArrayLength() > 0 ? result.GetProperty("data")[0] : null;
    }



    // a user's id, display_name, created_at, description, ..., null if there's no such user
    public static async Task<JsonElement?> GetUserInfoAsync(TwitchSession session, string login, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"users?login={E(login)}", null, ct);
        return result.GetProperty("data").GetArrayLength() > 0 ? result.GetProperty("data")[0] : null;
    }



    // a channel's clips, most viewed first (at most 100: one page)
    public static async Task<List<StreamAssist.Scripting.TwitchClip>> GetClipsAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"clips?broadcaster_id={E(broadcasterId)}&first=100", null, ct);
        return ClipsIn(result);
    }



    // one clip by its id (the last part of its link), null if there's no such clip
    public static async Task<StreamAssist.Scripting.TwitchClip?> GetClipAsync(TwitchSession session, string clipId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"clips?id={E(clipId)}", null, ct);
        return ClipsIn(result).FirstOrDefault();
    }



    private static List<StreamAssist.Scripting.TwitchClip> ClipsIn(JsonElement result) =>
        result.GetProperty("data").EnumerateArray().Select(clip => new StreamAssist.Scripting.TwitchClip(
            clip.GetProperty("id").GetString() ?? "",
            clip.GetProperty("url").GetString() ?? "",
            clip.GetProperty("title").GetString() ?? "",
            clip.GetProperty("broadcaster_name").GetString() ?? "",
            clip.GetProperty("duration").GetDouble(),
            clip.TryGetProperty("thumbnail_url", out var thumbnail) ? thumbnail.GetString() ?? "" : "",
            clip.TryGetProperty("view_count", out var views) ? views.GetInt32() : 0)).Where(c => c.Id != "").ToList();



    // a clip of the last ~30 seconds (only while live), returns its link
    public static async Task<string> CreateClipAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Post, $"clips?broadcaster_id={E(broadcasterId)}", null, ct);
        return $"https://clips.twitch.tv/{result.GetProperty("data")[0].GetProperty("id").GetString()}";
    }



    // a marker at the current point of the stream (only while live), shown in the stream's VOD
    public static async Task CreateMarkerAsync(TwitchSession session, string userId, string description, CancellationToken ct)
    {
        var body = new JsonObject { ["user_id"] = userId };
        if (description.Trim() != "") body["description"] = description.Trim();
        await HelixAsync(session, HttpMethod.Post, "streams/markers", body, ct);
    }



    public static async Task StartCommercialAsync(TwitchSession session, string broadcasterId, int seconds, CancellationToken ct) =>
        await HelixAsync(session, HttpMethod.Post, "channels/commercial", new JsonObject { ["broadcaster_id"] = broadcasterId, ["length"] = seconds }, ct);



    // polls and predictions (one of each can run at a time)



    public static async Task StartPollAsync(TwitchSession session, string broadcasterId, string title, IEnumerable<string> choices, int seconds, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["broadcaster_id"] = broadcasterId,
            ["title"] = title,
            ["choices"] = new JsonArray(choices.Select(c => (JsonNode)new JsonObject { ["title"] = c }).ToArray()),
            ["duration"] = seconds,
        };
        await HelixAsync(session, HttpMethod.Post, "polls", body, ct);
    }



    // the running poll's id, null if none is running
    public static async Task<string?> GetActivePollIdAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"polls?broadcaster_id={E(broadcasterId)}&first=1", null, ct);
        var data = result.GetProperty("data");
        return data.GetArrayLength() > 0 && data[0].GetProperty("status").GetString() == "ACTIVE" ? data[0].GetProperty("id").GetString() : null;
    }



    // status TERMINATED (ends it, results shown) or ARCHIVED (ends it, results hidden)
    public static async Task EndPollAsync(TwitchSession session, string broadcasterId, string pollId, string status, CancellationToken ct) =>
        await HelixAsync(session, HttpMethod.Patch, "polls", new JsonObject { ["broadcaster_id"] = broadcasterId, ["id"] = pollId, ["status"] = status }, ct);



    public static async Task StartPredictionAsync(TwitchSession session, string broadcasterId, string title, IEnumerable<string> outcomes, int seconds, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["broadcaster_id"] = broadcasterId,
            ["title"] = title,
            ["outcomes"] = new JsonArray(outcomes.Select(o => (JsonNode)new JsonObject { ["title"] = o }).ToArray()),
            ["prediction_window"] = seconds,
        };
        await HelixAsync(session, HttpMethod.Post, "predictions", body, ct);
    }



    // the prediction that's open or locked (id, outcomes with their titles and ids), null if there's none
    public static async Task<JsonElement?> GetCurrentPredictionAsync(TwitchSession session, string broadcasterId, CancellationToken ct)
    {
        var result = await HelixAsync(session, HttpMethod.Get, $"predictions?broadcaster_id={E(broadcasterId)}&first=1", null, ct);
        var data = result.GetProperty("data");
        return data.GetArrayLength() > 0 && data[0].GetProperty("status").GetString() is "ACTIVE" or "LOCKED" ? data[0] : null;
    }



    // status LOCKED (no more predicting), RESOLVED (with winningOutcomeId, points paid out) or CANCELED (points refunded)
    public static async Task EndPredictionAsync(TwitchSession session, string broadcasterId, string predictionId, string status, string? winningOutcomeId, CancellationToken ct)
    {
        var body = new JsonObject { ["broadcaster_id"] = broadcasterId, ["id"] = predictionId, ["status"] = status };
        if (winningOutcomeId != null) body["winning_outcome_id"] = winningOutcomeId;
        await HelixAsync(session, HttpMethod.Patch, "predictions", body, ct);
    }



    // your channel's VIPs and moderators (add = true, remove = false)



    public static async Task SetVipAsync(TwitchSession session, string broadcasterId, string userId, bool add, CancellationToken ct) =>
        await HelixAsync(session, add ? HttpMethod.Post : HttpMethod.Delete, $"channels/vips?broadcaster_id={E(broadcasterId)}&user_id={E(userId)}", null, ct);



    public static async Task SetModeratorAsync(TwitchSession session, string broadcasterId, string userId, bool add, CancellationToken ct) =>
        await HelixAsync(session, add ? HttpMethod.Post : HttpMethod.Delete, $"moderation/moderators?broadcaster_id={E(broadcasterId)}&user_id={E(userId)}", null, ct);



    private static string E(string value) => Uri.EscapeDataString(value);



    // helpers



    private static async Task<JsonElement> HelixAsync(TwitchSession session, HttpMethod method, string path, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{HelixUrl}/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        request.Headers.Add("Client-Id", session.ClientId);
        if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new TwitchUnauthorizedException(ReadMessage(text));
        if (!response.IsSuccessStatusCode) throw new Exception($"{(int)response.StatusCode} {ReadMessage(text)}");

        return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }



    private static async Task<JsonElement?> PostFormAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Http.PostAsync(url, new FormUrlEncodedContent(form), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new Exception($"Twitch said: {ReadMessage(body)}");

        return JsonDocument.Parse(body).RootElement.Clone();
    }



    // confidential apps (the only kind twitch lets you register now) must include their secret
    private static Dictionary<string, string> WithSecret(Dictionary<string, string> form, string clientSecret)
    {
        if (!string.IsNullOrWhiteSpace(clientSecret)) form["client_secret"] = clientSecret;
        return form;
    }



    // twitch errors look like {"status":400,"message":"..."}
    private static string ReadMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var message)) return message.GetString() ?? body;
        }
        catch (JsonException) { }

        return body;
    }
}
