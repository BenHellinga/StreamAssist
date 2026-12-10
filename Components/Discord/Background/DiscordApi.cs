using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace StreamAssist.Components.Discord.Background;



// discord refused the login code or refresh token (the login is gone)
public class DiscordUnauthorizedException(string message) : Exception(message);



// the only place that talks HTTP to Discord: turning a login code into tokens, refreshing them, and posting through a
// channel webhook. Mute / deafen don't go through here, they're commands to the Discord app (DiscordIpcClient)
public static class DiscordApi
{
    // the address (the tests point it at a pretend discord)
    public static string TokenUrl { get; set; } = "https://discord.com/api/oauth2/token";

    // rpc: talk to the Discord app at all; rpc.voice.read / write: read and change mute and deafen
    public static readonly string[] Scopes = ["rpc", "rpc.voice.read", "rpc.voice.write"];

    private static readonly HttpClient Http = new();



    // login



    public static Task<JsonElement> ExchangeCodeAsync(string clientId, string clientSecret, string redirectUri, string code, CancellationToken ct) =>
        TokenAsync(new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        }, ct);



    public static Task<JsonElement> RefreshAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct) =>
        TokenAsync(new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        }, ct);



    // webhooks



    // posts as the webhook (its name and picture are set in discord); everyone / here / role / user pings ping
    public static async Task PostWebhookAsync(string webhookUrl, string content, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["content"] = content,
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray("everyone", "roles", "users") },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, webhookUrl) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        using var response = await Http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return;

        throw new Exception(response.StatusCode switch
        {
            HttpStatusCode.NotFound or HttpStatusCode.Unauthorized => "webhook not found, it may have been deleted",
            HttpStatusCode.TooManyRequests => "posting too fast",
            _ => await MessageOfAsync(response, ct),
        });
    }



    // helpers



    private static async Task<JsonElement> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return JsonDocument.Parse(text).RootElement.Clone();

        var error = TryRead(text, "error");
        var description = TryRead(text, "error_description");
        if (error == "invalid_grant") throw new DiscordUnauthorizedException(description ?? "login refused");
        if (error == "invalid_client") throw new Exception("wrong client id or secret");
        throw new Exception(description ?? error ?? $"discord answered {(int)response.StatusCode}");
    }



    private static async Task<string> MessageOfAsync(HttpResponseMessage response, CancellationToken ct) =>
        TryRead(await response.Content.ReadAsStringAsync(ct), "message") ?? $"discord answered {(int)response.StatusCode}";



    private static string? TryRead(string json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
