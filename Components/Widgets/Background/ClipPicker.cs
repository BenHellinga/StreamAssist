using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StreamAssist.Components.Chatbot.Background;
using StreamAssist.Components.Widgets.Model;

namespace StreamAssist.Components.Widgets.Background;



// picks a random clip of a channel for a clip widget (the Play Clip block, and the widget box's Add to Queue through the
// WidgetManager): of its clips no longer than the widget's Max Length, one of the Top most viewed. Or finds the one clip
// a link is to (played whatever its length: it was asked for by name)
public static class ClipPicker
{
    // a clip link's id: clips.twitch.tv/<id>, clips.twitch.tv/embed?clip=<id> or twitch.tv/<channel>/clip/<id> (www. or
    // m. in front, https:// or not, anything after a ? ignored); null if it isn't one
    public static string? ClipIdOf(string link)
    {
        var text = link.Trim();
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;

        var host = uri.Host.ToLowerInvariant();
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = host switch
        {
            "clips.twitch.tv" when parts is ["embed"] => System.Web.HttpUtility.ParseQueryString(uri.Query)["clip"],
            "clips.twitch.tv" when parts.Length == 1 => parts[0],
            "twitch.tv" or "www.twitch.tv" or "m.twitch.tv" when parts.Length == 3 && parts[1].Equals("clip", StringComparison.OrdinalIgnoreCase) => parts[2],
            _ => null,
        };
        return id is { Length: > 0 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? id : null;
    }



    // the clip a link is to. Ok false: Twitch couldn't be asked or has no such clip (the chatbot said why)
    public static async Task<(bool Ok, ClipInfo? Clip)> TryFindAsync(ChatbotManager chatbot, string clipId, CancellationToken ct)
    {
        var (ok, clip) = await chatbot.TryGetClipAsync(clipId, ct);
        return ok && clip != null ? (true, new ClipInfo(clip.Id, clip.Url, clip.Title, clip.Channel, clip.Seconds, clip.Thumbnail)) : (false, null);
    }



    // Ok false: Twitch couldn't be asked (the chatbot said why). Clip null: the channel has none that fit. Channel: its
    // display name (as typed if it has no clips)
    public static async Task<(bool Ok, ClipInfo? Clip, string Channel)> TryPickAsync(ChatbotManager chatbot, ClipWidget widget, string channel, CancellationToken ct)
    {
        var (ok, clips) = await chatbot.TryGetClipsAsync(channel, ct);
        if (!ok || clips == null) return (false, null, channel);

        var fitting = clips.OrderByDescending(c => c.Views).Select(c => new ClipInfo(c.Id, c.Url, c.Title, c.Channel, c.Seconds, c.Thumbnail))
            .Where(widget.Allows).Take(widget.TopClips).ToList();
        var name = clips.FirstOrDefault()?.Channel ?? channel;
        return (true, fitting.Count == 0 ? null : fitting[Random.Shared.Next(fitting.Count)], name);
    }
}
