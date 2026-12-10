namespace StreamAssist.Scripting;



/// <summary>Dock names with a meaning of their own.</summary>
public static class Docks
{
    /// <summary>
    /// "No Dock": a timer, sound or speech sent here runs in the background, where nothing shows it or can stop it (for
    /// lots of short sounds that would crowd a dock). Leaving the dock out sends it to the built-in one instead.
    /// </summary>
    public const string None = "No Dock";
}



/// <summary>Turn something on, off, or the other way round from how it is now.</summary>
public enum Switch
{
    /// <summary>Turn it on (already on: nothing happens).</summary>
    On,

    /// <summary>Turn it off (already off: nothing happens).</summary>
    Off,

    /// <summary>On if it's off, off if it's on.</summary>
    Toggle,
}
