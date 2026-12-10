using System.Threading.Tasks;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Components.Discord.Background;
using StreamAssist.Core.Connections;
using StreamAssist.Core.Utilities;
using StreamAssist.Scripting;
using StreamAssist.Shell;

namespace StreamAssist.Components.CSharp.Api;



// IDiscord: the discord manager does each request and logs its own failures (so those throw already logged)
public sealed class DiscordScriptApi(TriggerContext context) : ScriptApiPart(context), IDiscord
{
    private const int MaxMessageLength = 2000; // discord's limit for one message

    private static DiscordManager Discord => Need(GlobalContext.DiscordManager, "discord");



    public bool IsConnected => UiThread.Run<bool>(() => GlobalContext.DiscordManager?.Status == ConnectionStatus.Connected);



    public Task<bool> IsDeafenedAsync() => UiThread.RunAsync<bool>(async () =>
    {
        var (ok, deafened, _) = await Discord.TryGetVoiceAsync(Token);
        return ok ? deafened : throw Logged("deafen not read");
    });



    public Task SetDeafenedAsync(Switch change) => UiThread.RunAsync(async () =>
    {
        if (!await Discord.TrySetDeafenedAsync(OnOf(change), Token)) throw Logged("deafen not set");
    });



    public Task<bool> IsMutedAsync() => UiThread.RunAsync<bool>(async () =>
    {
        var (ok, _, muted) = await Discord.TryGetVoiceAsync(Token);
        return ok ? muted : throw Logged("mute not read");
    });



    public Task SetMutedAsync(Switch change) => UiThread.RunAsync(async () =>
    {
        if (!await Discord.TrySetMutedAsync(OnOf(change), Token)) throw Logged("mute not set");
    });



    public Task PostAsync(string message) => UiThread.RunAsync(async () =>
    {
        var discord = Discord;
        if (message.Trim() == "") throw Error("nothing to post");
        if (message.Length > MaxMessageLength) throw Error($"message over {MaxMessageLength} characters");
        if (!await discord.TryPostAsync(message, Token)) throw Logged("not posted");
    });



    private static bool? OnOf(Switch change) => change switch { Switch.On => true, Switch.Off => false, _ => null };
}
