using System.Collections.Generic;
using System.Threading.Tasks;

namespace StreamAssist.Scripting;



/// <summary>
/// Sounds and text to speech, played by the app (its own audio, not OBS's), on a sound dock where they can be skipped or
/// stopped: the one named, or with none the built-in ones (sounds on Sounds, all at once; speech on TTS, one at a time).
/// The built-in docks run even while they aren't on the dashboard. <see cref="Docks.None"/> plays it straight away,
/// where nothing can stop it (e.g. lots of short sounds). Volume is 0 to 1.
/// </summary>
public interface ISound
{
    /// <summary>
    /// Plays an .mp3 or .wav file inside Assets (e.g. "Sounds/airhorn.mp3"); a folder plays one of its sounds at random,
    /// each as likely as the weight its file name ends with in brackets ("laugh1 [200].wav"; none: 1, "[0]": never).
    /// <paramref name="waitUntilDone"/> waits until it has finished (or was stopped).
    /// </summary>
    Task PlayAsync(string file, double volume = 1, string? dock = null, string? device = null, bool waitUntilDone = false);

    /// <summary>
    /// Reads text out loud with a Windows voice or a Kokoro voice (null: the default). Speed is -10 (slowest) to 10.
    /// <paramref name="waitUntilDone"/> waits until it has finished speaking (or was stopped).
    /// </summary>
    Task SpeakAsync(string text, string? voice = null, int speed = 0, double volume = 1, string? dock = null, string? device = null, bool waitUntilDone = false);

    /// <summary>Every voice <see cref="SpeakAsync"/> can use, by name (the first is "Default").</summary>
    IReadOnlyList<string> Voices { get; }

    /// <summary>
    /// Every voice with its language, accent and gender (not "Default"), e.g. to pick one at random from the British
    /// ones: <c>Sound.VoiceList.Where(v => v.Accent == "UK")</c>. Pass its <see cref="Voice.Name"/> to <see cref="SpeakAsync"/>.
    /// </summary>
    IReadOnlyList<Voice> VoiceList { get; }

    /// <summary>Every audio output device by name (null or "Default" plays on the default one).</summary>
    IReadOnlyList<string> OutputDevices { get; }
}



/// <summary>
/// A voice <see cref="ISound.SpeakAsync"/> can use. <see cref="Language"/> is the language it was made for (e.g.
/// "English", "Japanese"; every voice can read English text, with its accent), <see cref="Accent"/> where it's from
/// (e.g. "US", "UK", "Japanese").
/// </summary>
public sealed record Voice(string Name, string Language, string Accent, VoiceGender Gender, bool IsKokoro);



/// <summary>A voice's gender.</summary>
public enum VoiceGender { Female, Male, Unknown }
