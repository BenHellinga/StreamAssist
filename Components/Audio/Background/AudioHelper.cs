using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using StreamAssist.Components.Dashboard.Model;
using StreamAssist.Components.OutputConsole.Model;
using StreamAssist.Core.Persistence;

namespace StreamAssist.Components.Audio.Background;



public static class AudioHelper
{
    // const



    public const string DefaultDevice = "Default";



    // private



    private static readonly MMDeviceEnumerator DeviceEnumerator = new();



    // helpers



    // plays a sound straight away, over anything else playing, with no way to stop it (a sound with no dock). path is
    // inside Assets/ (e.g. "Sounds/boom.mp3", see AppPaths), never anywhere else on the PC
    // one of the files at random, each as likely as the weight its name ends with in brackets ("laugh1 [200].wav" is 200,
    // "[0.5]" works, "[0]" is never picked), 1 without one, so a folder with no weights picks evenly. The weights live in
    // the names so the folder can change without touching any script. Null if every weight is 0
    public static string? PickWeighted(IReadOnlyList<string> files, Random? random = null)
    {
        var weights = files.Select(f => WeightOf(System.IO.Path.GetFileNameWithoutExtension(f))).ToList();
        var total = weights.Sum();
        if (total <= 0) return null;

        var pick = (random ?? Random.Shared).NextDouble() * total;
        for (var i = 0; i < files.Count; i++)
        {
            pick -= weights[i];
            if (pick < 0 && weights[i] > 0) return files[i];
        }
        return files[weights.FindLastIndex(w => w > 0)];
    }



    // the [number] at the end of a file's name (without its extension), 1 without one
    public static double WeightOf(string name)
    {
        var match = WeightPattern.Match(name);
        return match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var weight) ? weight : 1;
    }

    private static readonly System.Text.RegularExpressions.Regex WeightPattern = new(@"\[\s*(\d+(?:\.\d+)?)\s*\]\s*$");



    public static bool TryPlaySound(string path, float volume = 1.0f, string? deviceName = null)
    {
        if (TryOpenSound(path, volume, deviceName) is not { } playback) return false;

        playback.Start(() => { });
        return true;
    }



    // a sound ready to play (not started), e.g. for a sound dock's queue; null if it can't be (logged). A folder gives
    // one of its sounds at random (e.g. Sounds/hype for variety), weighted by the [number] a file's name ends with (PickWeighted)
    public static SoundPlayback? TryOpenSound(string path, float volume = 1.0f, string? deviceName = null)
    {
        if (!AppPaths.TryResolveAsset(path, out var fullPath, out var error))
        {
            AppLog.WriteError($"can't play '{path}' ({error})");
            return null;
        }

        if (System.IO.Directory.Exists(fullPath))
        {
            var sounds = System.IO.Directory.GetFiles(fullPath).Where(IsSound).ToArray();
            if (sounds.Length == 0)
            {
                AppLog.WriteError($"can't play '{path}' (no sounds in that folder)");
                return null;
            }
            if (PickWeighted(sounds) is not { } picked)
            {
                AppLog.WriteError($"can't play '{path}' (every sound in that folder has weight 0)");
                return null;
            }
            fullPath = picked;
        }

        if (!TryGetDeviceByString(deviceName, out var device)) return null;

        WaveStream audioFile;
        try
        {
            audioFile = OpenFile(fullPath);
        }
        catch (Exception)
        {
            AppLog.WriteError($"can't load sound '{path}' ({System.IO.Path.GetFileName(fullPath)} isn't a sound it can read)");
            return null;
        }

        if (audioFile is AudioFileReader reader)
        {
            reader.Volume = volume;
            return new SoundPlayback(device, reader, reader);
        }
        return new SoundPlayback(device, new SampleChannel(audioFile, true) { Volume = volume }.ToWaveProvider(), audioFile);
    }



    // an audio file to read: NAudio's own reader, or Windows' (Media Foundation) for what it can't read, like 24-bit
    // "extensible" .wav files (its ACM conversion has no driver for them). Throws if neither can
    public static WaveStream OpenFile(string fullPath)
    {
        try
        {
            return new AudioFileReader(fullPath);
        }
        catch (Exception)
        {
            return new MediaFoundationReader(fullPath);
        }
    }



    // audio already in memory (e.g. Speak Text's speech), ready to play on a device (null if the device isn't there,
    // logged). It owns the stream from here and disposes it
    public static SoundPlayback? TryOpenWave(WaveStream wave, float volume, string? deviceName)
    {
        if (!TryGetDeviceByString(deviceName, out var device))
        {
            wave.Dispose();
            return null;
        }

        return new SoundPlayback(device, new VolumeSampleProvider(wave.ToSampleProvider()) { Volume = volume }.ToWaveProvider(), wave);
    }



    // samples made as they play (e.g. an alert's sound, faded with its picture), ready to play on a device (null if the
    // device isn't there, logged). It owns source (what the samples are read from) and disposes it
    public static SoundPlayback? TryOpenSamples(ISampleProvider samples, IDisposable source, string? deviceName)
    {
        if (!TryGetDeviceByString(deviceName, out var device))
        {
            source.Dispose();
            return null;
        }

        return new SoundPlayback(device, samples.ToWaveProvider(), source);
    }



    private static bool IsSound(string file) =>
        new[] { ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".aac", ".wma" }.Contains(System.IO.Path.GetExtension(file).ToLowerInvariant());



    public static List<string> GetDeviceNames()
    {
        return DeviceEnumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .Select(d => d.FriendlyName)
            .ToList();
    }



    public static bool TryGetDeviceByString(string? deviceName, out MMDevice device)
    {
        if (string.IsNullOrWhiteSpace(deviceName) || deviceName == DefaultDevice)
        {
            device = DeviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);;
            return true;
        }

        var match = DeviceEnumerator
            .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains(deviceName, StringComparison.OrdinalIgnoreCase));

        if (match == null)
        {
            AppLog.WriteError($"audio device '{deviceName}' not found");
            device = null!;
            return false;
        }

        device = match;
        return true;
    }
}



// one sound on its device, made ready by AudioHelper: Start plays it (finished comes on the UI thread when it has played
// or was stopped), Stop ends it early. Either way its device and stream are freed once, at the end
public sealed class SoundPlayback : ISoundPlayback
{
    private readonly WasapiOut _output;
    private readonly IDisposable _source;
    private Action? _finished;
    private bool _started;
    private bool _freed;



    internal SoundPlayback(MMDevice device, IWaveProvider provider, IDisposable source)
    {
        _output = new WasapiOut(device, AudioClientShareMode.Shared, true, 100);
        _output.Init(provider);
        _source = source;
        _output.PlaybackStopped += OnStopped;
    }



    public void Start(Action finished)
    {
        if (_started || _freed) return;

        _started = true;
        _finished = finished;
        _output.Play();
    }



    public void Pause()
    {
        if (_started && !_freed) _output.Pause();
    }



    public void Resume()
    {
        if (_started && !_freed) _output.Play();
    }



    public void Stop()
    {
        if (_started) _output.Stop(); // PlaybackStopped frees it
        else Free();
    }



    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        Free();
        var finished = _finished;
        if (finished != null) Avalonia.Threading.Dispatcher.UIThread.Post(finished);
    }



    private void Free()
    {
        if (_freed) return;

        _freed = true;
        _output.PlaybackStopped -= OnStopped;
        _output.Dispose();
        _source.Dispose();
    }
}
