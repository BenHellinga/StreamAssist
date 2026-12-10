using System;
using System.Text.Json.Serialization;
using StreamAssist.Components.Discord.Model;
using StreamAssist.Core.Persistence;

namespace StreamAssist.Components.Discord.Background;



// the "discordApp" section of Config/auth.json
public class DiscordAppData
{
    [JsonPropertyName("clientId")] public string ClientId { get; set; } = "";
    [JsonPropertyName("clientSecret")] public string ClientSecret { get; set; } = "";
    [JsonPropertyName("webhookUrl")] public string WebhookUrl { get; set; } = "";
}



// saves the Discord settings whenever one changes (they change rarely, so no delay): connect on startup to
// Config/discord.json, the app's id / secret and the webhook to Config/auth.json
public class DiscordSaveManager : IDisposable
{
    // private



    private const string FileName = "discord";
    private const string CredentialsSection = "discordApp";
    private readonly DiscordComponentModel _model;



    // constructor



    public DiscordSaveManager(DiscordComponentModel model)
    {
        _model = model;
        _model.Changed += OnModelChanged;
    }



    // public api



    public static DiscordComponentModel Load()
    {
        var model = JsonFileStore.LoadOrReset<DiscordComponentModel>(FileName);
        var app = CredentialStore.Load<DiscordAppData>(CredentialsSection);
        model.LoadSecrets(app.ClientId, app.ClientSecret, app.WebhookUrl);
        return model;
    }



    // model callbacks



    private void OnModelChanged()
    {
        JsonFileStore.Save(FileName, _model);
        CredentialStore.Save(CredentialsSection, new DiscordAppData { ClientId = _model.ClientId, ClientSecret = _model.ClientSecret, WebhookUrl = _model.WebhookUrl });
    }



    // disposal



    public void Dispose() => _model.Changed -= OnModelChanged;
}
