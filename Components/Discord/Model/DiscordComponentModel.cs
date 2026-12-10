using System;
using System.Text.Json.Serialization;
using StreamAssist.Core.Mvvm;

namespace StreamAssist.Components.Discord.Model;



// the Discord connection settings: your app on discord.com/developers (Client ID and Secret, for mute / deafen through
// the Discord app on this computer), a channel webhook (for posting) and whether to connect. Connect on startup is saved
// to Config/discord.json, the rest to the "discordApp" section of Config/auth.json (both by DiscordSaveManager). The
// login itself (tokens) is kept by DiscordManager in the "discordLogin" section
public class DiscordComponentModel : ModelBase
{
    // constants



    // the app on discord.com/developers needs this exact redirect (OAuth2 > Redirects), discord checks the login against
    // it even though nothing is ever opened there
    public const string RedirectUri = "http://localhost";



    // private



    private string _clientId;
    private string _clientSecret;
    private string _webhookUrl;
    private bool _connectOnStartup;
    private bool _isEnabled;



    // public



    [JsonIgnore] public string ClientId => _clientId; // saved to auth.json, never to discord.json
    [JsonIgnore] public string ClientSecret => _clientSecret; // saved to auth.json
    [JsonIgnore] public string WebhookUrl => _webhookUrl; // saved to auth.json (anyone with it can post in the channel)
    [JsonIgnore] public bool ConnectOnStartup => _connectOnStartup; // saved
    [JsonIgnore] public bool IsEnabled => _isEnabled; // this session only (starts as the setting above)



    // json



    [JsonInclude] [JsonPropertyName("connectOnStartup")]
    private bool JsonConnectOnStartup
    {
        get => _connectOnStartup;
        set => _connectOnStartup = _isEnabled = value;
    }



    // events



    public event Action? ConnectionChanged; // the app's id / secret changed, connect/disconnect, or a reconnect was asked for
    public event Action? Changed; // a saved setting changed (id, secret, webhook, connect on startup)



    // constructor



    public DiscordComponentModel()
    {
        _clientId = "";
        _clientSecret = "";
        _webhookUrl = "";
        _connectOnStartup = false;
        _isEnabled = false;
    }



    // public api



    // the Connections tab saves its boxes when Connect is pressed
    public void SetCredentials(string clientId, string clientSecret)
    {
        var id = clientId.Trim();
        var secret = clientSecret.Trim();
        if (id == _clientId && secret == _clientSecret) return;

        _clientId = id;
        _clientSecret = secret;

        Changed?.Invoke();
        ConnectionChanged?.Invoke();
    }



    // the webhook doesn't need the connection, so changing it doesn't reconnect
    public void SetWebhookUrl(string webhookUrl)
    {
        var trimmed = webhookUrl.Trim();
        if (trimmed == _webhookUrl) return;

        _webhookUrl = trimmed;
        Changed?.Invoke();
    }



    public void SetIsEnabled(bool isEnabled)
    {
        if (isEnabled == _isEnabled) return;

        _isEnabled = isEnabled;
        ConnectionChanged?.Invoke();
    }



    // try again now (e.g. after a failed attempt), connecting if it wasn't
    public void Reconnect()
    {
        if (!_isEnabled) SetIsEnabled(true);
        else ConnectionChanged?.Invoke();
    }



    public void SetConnectOnStartup(bool connectOnStartup)
    {
        if (connectOnStartup == _connectOnStartup) return;

        _connectOnStartup = connectOnStartup;
        Changed?.Invoke();
    }



    // only for loading: these come from auth.json, not discord.json
    public void LoadSecrets(string clientId, string clientSecret, string webhookUrl)
    {
        _clientId = clientId;
        _clientSecret = clientSecret;
        _webhookUrl = webhookUrl;
    }



    // disposal



    public override void Dispose() { }
}
