using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using StreamAssist.Components.Discord.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Connections;
using StreamAssist.Core.Persistence;

namespace StreamAssist.Components.Discord.Background;



// the "discordLogin" section of Config/auth.json: the tokens, and which app (client id) made them
public class DiscordLoginData
{
    [JsonPropertyName("clientId")] public string ClientId { get; set; } = "";
    [JsonPropertyName("accessToken")] public string AccessToken { get; set; } = "";
    [JsonPropertyName("refreshToken")] public string RefreshToken { get; set; } = "";
    [JsonPropertyName("expiresAt")] public DateTime ExpiresAt { get; set; }
}



// where the login is kept (auth.json, the tests keep it in memory instead)
public class DiscordLoginStore
{
    private const string Section = "discordLogin";

    public virtual bool IsReadable => CredentialStore.IsReadable;

    public virtual DiscordLoginData Load() => CredentialStore.Load<DiscordLoginData>(Section);

    public virtual void Save(DiscordLoginData login) => CredentialStore.Save(Section, login);
}



// keeps the connection to the Discord app open on this computer and does what the API asks. Connecting is one attempt
// like every connection: it opens discord's local pipe, then logs in with the saved login (refreshed if it has under a
// day left), or the first time asks discord to show its "Authorize" popup and waits for it. Logins last a week and the
// pipe stays logged in once it is, so there's no background check; discord closing ends the connection (said once, Retry
// connects again). Posting goes through the webhook and doesn't need the connection. Each request logs its own failure
// and returns false, so the caller doesn't have to
public class DiscordManager : IDisposable
{
    // private



    private static readonly TimeSpan RefreshBefore = TimeSpan.FromDays(1);

    private readonly DiscordComponentModel _model;
    private readonly DiscordLoginStore _store;
    private readonly string _pipeName;
    private CancellationTokenSource? _run;
    private DiscordIpcClient? _connecting; // the pipe while connecting (Disconnect closes it, which ends a waiting popup)
    private DiscordIpcClient? _client; // set while connected



    // public



    public ConnectionStatus Status { get; private set; }
    public string StatusMessage { get; private set; } // short, e.g. "Connected to budder"
    public bool IsConnected => _client != null;



    // events



    public event Action? StatusChanged; // always on the UI thread



    // constructor



    // pipeName: discord's pipes are discord-ipc-0 to -9 (the tests use their own)
    public DiscordManager(DiscordComponentModel model, DiscordLoginStore? store = null, string pipeName = "discord-ipc")
    {
        _model = model;
        _store = store ?? new DiscordLoginStore();
        _pipeName = pipeName;
        _run = null;
        _connecting = null;
        _client = null;

        Status = ConnectionStatus.NotConnected;
        StatusMessage = "Not connected";

        _model.ConnectionChanged += OnConnectionChanged;

        if (_model.IsEnabled) Start();
    }



    // voice



    // (Ok, Deafened, Muted)
    public async Task<(bool Ok, bool Deafened, bool Muted)> TryGetVoiceAsync(CancellationToken ct = default)
    {
        var (ok, voice) = await TryRequestAsync("read discord voice settings", (client, c) => client.SendAsync("GET_VOICE_SETTINGS", new JsonObject(), c), ct);
        return ok ? (true, voice.GetProperty("deaf").GetBoolean(), voice.GetProperty("mute").GetBoolean()) : (false, false, false);
    }



    // on: true / false, null toggles
    public Task<bool> TrySetDeafenedAsync(bool? on, CancellationToken ct = default) => TrySetVoiceAsync("deaf", on is false ? "undeafen" : "deafen", on, ct);



    // on: true / false, null toggles
    public Task<bool> TrySetMutedAsync(bool? on, CancellationToken ct = default) => TrySetVoiceAsync("mute", on is false ? "unmute" : "mute", on, ct);



    // posting



    // through the webhook set on the Connections tab, whether or not the Discord app is connected
    public async Task<bool> TryPostAsync(string message, CancellationToken ct = default)
    {
        var webhook = _model.WebhookUrl;
        if (webhook == "")
        {
            AppLog.WriteError("can't post to discord, no webhook set");
            return false;
        }
        if (!Uri.TryCreate(webhook, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            AppLog.WriteError("can't post to discord, webhook isn't a link");
            return false;
        }

        try
        {
            await DiscordApi.PostWebhookAsync(webhook, message, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"can't post to discord ({ex.Message})");
            return false;
        }
    }



    // model callbacks



    // the app's id / secret or enabled changed, or a reconnect was asked for
    private void OnConnectionChanged()
    {
        Stop();
        if (_model.IsEnabled) Start();
    }



    // connection



    private void Start()
    {
        _run = new CancellationTokenSource();
        _ = ConnectAsync(_model.ClientId, _model.ClientSecret, _run.Token);
    }



    private void Stop()
    {
        _run?.Cancel();
        _run?.Dispose();
        _run = null;
        Interlocked.Exchange(ref _connecting, null)?.Dispose();
        Interlocked.Exchange(ref _client, null)?.Dispose();
        SetStatus(ConnectionStatus.NotConnected, "Not connected");
    }



    private async Task ConnectAsync(string clientId, string clientSecret, CancellationToken ct)
    {
        SetStatus(ConnectionStatus.Connecting, "Connecting...");

        if (clientId == "" || clientSecret == "")
        {
            SetStatus(ConnectionStatus.Failed, "Not connected");
            AppLog.WriteError($"can't connect to discord, no client {(clientId == "" ? "id" : "secret")}");
            return;
        }
        if (!_store.IsReadable)
        {
            SetStatus(ConnectionStatus.Failed, "Not connected");
            AppLog.WriteError("can't connect to discord, auth.json can't be read");
            return;
        }

        DiscordIpcClient? client = null;
        try
        {
            client = await DiscordIpcClient.ConnectAsync(_pipeName, clientId, ct);
            if (ct.IsCancellationRequested) { client.Dispose(); return; }
            _connecting = client;

            // the saved login if this app made it (refreshed when it's nearly out), else discord's popup
            var (login, saved) = await SavedLoginAsync(clientId, clientSecret, ct);
            login ??= await AuthorizeAsync(client, clientId, clientSecret, ct);
            _store.Save(login);

            JsonElement me;
            try
            {
                me = await client.SendAsync("AUTHENTICATE", new JsonObject { ["access_token"] = login.AccessToken }, ct);
            }
            catch (DiscordRpcException) when (saved)
            {
                // the saved login was taken back (e.g. the app was removed under Settings > Authorized Apps): ask again
                _store.Save(new DiscordLoginData());
                login = await AuthorizeAsync(client, clientId, clientSecret, ct);
                _store.Save(login);
                me = await client.SendAsync("AUTHENTICATE", new JsonObject { ["access_token"] = login.AccessToken }, ct);
            }

            var user = me.GetProperty("user");
            var name = user.TryGetProperty("global_name", out var global) && global.GetString() is { Length: > 0 } shown ? shown : user.GetProperty("username").GetString();

            if (ct.IsCancellationRequested || Interlocked.CompareExchange(ref _connecting, null, client) != client) { client.Dispose(); return; }
            client.Closed += OnClientClosed;
            _client = client;
            SetStatus(ConnectionStatus.Connected, $"Connected to {name}");
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            client?.Dispose();
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _connecting, null, client);
            client?.Dispose();
            SetStatus(ConnectionStatus.Failed, "Not connected");
            AppLog.WriteError($"can't connect to discord ({Reason(ex)})");
        }
    }



    // the saved login (Saved true) if this app made it, refreshed when it has under a day left; null when there's none
    // or discord forgot it
    private async Task<(DiscordLoginData? Login, bool Saved)> SavedLoginAsync(string clientId, string clientSecret, CancellationToken ct)
    {
        var saved = _store.Load();
        if (saved.ClientId != clientId || saved.RefreshToken == "") return (null, false);
        if (saved.ExpiresAt - DateTime.UtcNow > RefreshBefore) return (saved, true);

        try
        {
            return (ToLogin(clientId, await DiscordApi.RefreshAsync(clientId, clientSecret, saved.RefreshToken, ct), saved.RefreshToken), true);
        }
        catch (DiscordUnauthorizedException)
        {
            _store.Save(new DiscordLoginData()); // discord forgot it, so ask again
            return (null, false);
        }
    }



    // discord shows its "Authorize" popup for this app; pressing it gives a code, which becomes the login
    private async Task<DiscordLoginData> AuthorizeAsync(DiscordIpcClient client, string clientId, string clientSecret, CancellationToken ct)
    {
        SetStatus(ConnectionStatus.Connecting, "Waiting for approval");
        AppLog.WritePrompt("discord login, press authorize in discord");

        var args = new JsonObject { ["client_id"] = clientId, ["scopes"] = new JsonArray(DiscordApi.Scopes.Select(s => (JsonNode)s!).ToArray()) };
        var answer = await client.SendAsync("AUTHORIZE", args, ct);
        var code = answer.GetProperty("code").GetString()!;

        SetStatus(ConnectionStatus.Connecting, "Connecting...");
        return ToLogin(clientId, await DiscordApi.ExchangeCodeAsync(clientId, clientSecret, DiscordComponentModel.RedirectUri, code, ct), "");
    }



    private static DiscordLoginData ToLogin(string clientId, JsonElement tokens, string oldRefreshToken) => new()
    {
        ClientId = clientId,
        AccessToken = tokens.GetProperty("access_token").GetString()!,
        RefreshToken = tokens.TryGetProperty("refresh_token", out var refresh) && refresh.GetString() is { Length: > 0 } fresh ? fresh : oldRefreshToken,
        ExpiresAt = DateTime.UtcNow.AddSeconds(tokens.GetProperty("expires_in").GetInt32()),
    };



    // discord closed (or was restarted): say so once, Retry connects again
    private void OnClientClosed(DiscordIpcClient client)
    {
        if (Interlocked.CompareExchange(ref _client, null, client) != client) return;

        client.Dispose();
        SetStatus(ConnectionStatus.Failed, "Disconnected");
        AppLog.WriteWarning("discord disconnected (discord closed)");
    }



    // requests



    // a voice setting ("deaf" / "mute") set to on, or toggled from how it is when on is null
    private async Task<bool> TrySetVoiceAsync(string setting, string what, bool? on, CancellationToken ct) =>
        (await TryRequestAsync($"{what} in discord", async (client, c) =>
        {
            var wanted = on ?? !(await client.SendAsync("GET_VOICE_SETTINGS", new JsonObject(), c)).GetProperty(setting).GetBoolean();
            await client.SendAsync("SET_VOICE_SETTINGS", new JsonObject { [setting] = wanted }, c);
            return default(JsonElement);
        }, ct)).Ok;



    // runs a command on the connection, logging why if it fails (Value is default then)
    private async Task<(bool Ok, JsonElement Value)> TryRequestAsync(string what, Func<DiscordIpcClient, CancellationToken, Task<JsonElement>> request, CancellationToken ct)
    {
        var client = _client;
        if (client == null)
        {
            AppLog.WriteError($"can't {what}, discord not connected");
            return (false, default);
        }

        try
        {
            return (true, await request(client, ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"can't {what} ({Reason(ex)})");
            return (false, default);
        }
    }



    private static string Reason(Exception ex) => ex is IOException ? "discord closed" : ex.Message;



    // status



    // can be called from any thread, listeners always get it on the UI thread
    private void SetStatus(ConnectionStatus status, string message) => Dispatcher.UIThread.Post(() =>
    {
        if (status == Status && message == StatusMessage) return;

        Status = status;
        StatusMessage = message;
        StatusChanged?.Invoke();
    });



    // disposal



    public void Dispose()
    {
        _model.ConnectionChanged -= OnConnectionChanged;
        _run?.Cancel();
        _run?.Dispose();
        _run = null;
        Interlocked.Exchange(ref _connecting, null)?.Dispose();
        Interlocked.Exchange(ref _client, null)?.Dispose();
    }
}
