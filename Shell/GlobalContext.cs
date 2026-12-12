using StreamAssist.Components.Audio.Background;
using StreamAssist.Components.Audio.Model;
using StreamAssist.Components.Chatbot.Background;
using StreamAssist.Components.Chatbot.Model;
using StreamAssist.Components.Data.Model;
using StreamAssist.Components.Input.Background;
using StreamAssist.Components.Input.Model;
using StreamAssist.Components.OBS.Background;
using StreamAssist.Components.OBS.Model;
using StreamAssist.Components.Discord.Background;
using StreamAssist.Components.Discord.Model;
using StreamAssist.Components.Spotify.Background;
using StreamAssist.Components.Spotify.Model;
using StreamAssist.Components.Dashboard.Model;
using StreamAssist.Components.Theme.Model;
using StreamAssist.Components.Widgets.Model;
using StreamAssist.Components.Scripts.Model;

namespace StreamAssist.Shell;



public static class GlobalContext
{
    public static InputComponentModel? InputComponentModel { get; set; }

    public static DeviceInputManager? DeviceInputManager { get; set; } // which keys are held right now

    public static VoicemeeterManager? VoicemeeterManager {get; set; }

    public static AudioComponentModel? AudioComponentModel { get; set; } // e.g. to connect/disconnect Voicemeeter

    public static WindowLayoutModel? WindowLayoutModel { get; set; }

    public static ChatbotComponentModel? ChatbotComponentModel { get; set; }

    public static ChatbotManager? ChatbotManager { get; set; } // e.g. for sending chat messages

    public static ObsComponentModel? ObsComponentModel { get; set; }

    public static DataModel? DataModel { get; set; } // tables and variables

    public static ObsManager? ObsManager { get; set; } // e.g. for switching scenes

    public static SpotifyComponentModel? SpotifyComponentModel { get; set; }

    public static SpotifyManager? SpotifyManager { get; set; } // e.g. for playing a song

    public static DiscordComponentModel? DiscordComponentModel { get; set; }

    public static DiscordManager? DiscordManager { get; set; } // e.g. for deafening

    public static DashboardComponentModel? DashboardComponentModel { get; set; } // e.g. for writing to a console dock

    public static ThemeComponentModel? ThemeComponentModel { get; set; } // e.g. for switching themes

    public static WidgetsComponentModel? WidgetsComponentModel { get; set; } // e.g. for spinning a wheel

    public static ScriptsComponentModel? ScriptsComponentModel { get; set; } // Run Script finds scripts here

    public static StreamAssist.Components.CSharp.Background.ScriptManager? ScriptManager { get; set; } // C# scripts: open, compile status

    public static UndoHistory? UndoHistory { get; set; } // e.g. a drag on a canvas is held as one step
}