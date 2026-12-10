using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// Discord (the Connections tab). Mute and deafen go through the Discord app open on this computer (it has to be
/// running and connected); posting goes through the channel webhook set on the Connections tab and works whether or not
/// Discord is open. A request that fails is logged and throws a <see cref="StreamAssistException"/>.
/// </summary>
public interface IDiscord
{
    /// <summary>Whether the Discord app is connected (mute and deafen need it, posting doesn't).</summary>
    bool IsConnected { get; }

    /// <summary>Whether you're deafened in Discord.</summary>
    Task<bool> IsDeafenedAsync();

    /// <summary>Deafens (On), undeafens (Off) or toggles it. Already that way: nothing happens.</summary>
    Task SetDeafenedAsync(Switch change);

    /// <summary>Whether your microphone is muted in Discord.</summary>
    Task<bool> IsMutedAsync();

    /// <summary>Mutes (On), unmutes (Off) or toggles your microphone. Already that way: nothing happens.</summary>
    Task SetMutedAsync(Switch change);

    /// <summary>
    /// Posts a message in the webhook's channel (up to 2000 characters). <c>@everyone</c>, <c>@here</c> and
    /// <c>&lt;@&amp;roleId&gt;</c> ping like they would from you.
    /// </summary>
    Task PostAsync(string message);
}
