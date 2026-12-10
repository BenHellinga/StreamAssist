using System;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using StreamAssist.Components.Widgets.Model;

namespace StreamAssist.Components.Widgets.Background;



// what the app learns from an alert's video through Windows (Media Foundation, the same as it plays .mp3s with): its
// length, and its sound, which the app plays itself (the page plays the video muted). A .webm Windows can't open still
// gets its length from the file itself; its sound then needs the alert's Sound file instead
public static class AlertMedia
{
    // constants



    private const int NoSuchStream = unchecked((int)0xC00D36B3); // MF_E_INVALIDSTREAMNUMBER: the file has no audio



    // public api



    // its length in seconds, null if it can't be read
    public static double? LengthOf(string fullPath)
    {
        if (MediaFoundationLength(fullPath) is { } seconds) return seconds;
        return Path.GetExtension(fullPath).Equals(".webm", StringComparison.OrdinalIgnoreCase) ? WebmLength(fullPath) : null;
    }



    // a video's sound ready to read; null with no error for one with no sound, null with why for one Windows can't play
    public static (WaveStream? Wave, string Error) OpenVideoSound(string fullPath)
    {
        try
        {
            MediaFoundationApi.Startup();
            if (!HasAudio(fullPath)) return (null, "");
            return (new MediaFoundationReader(fullPath), "");
        }
        catch (Exception)
        {
            return (null, "windows can't play its sound, set a Sound file");
        }
    }



    // helpers



    private static bool HasAudio(string fullPath)
    {
        var reader = CreateReader(fullPath);
        try
        {
            reader.GetNativeMediaType(MediaFoundationInterop.MF_SOURCE_READER_FIRST_AUDIO_STREAM, 0, out var type);
            Release(type);
            return true;
        }
        catch (COMException ex) when (ex.HResult == NoSuchStream)
        {
            return false;
        }
        finally
        {
            Release(reader);
        }
    }



    private static double? MediaFoundationLength(string fullPath)
    {
        IMFSourceReader? reader = null;
        var variant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariant>());
        try
        {
            MediaFoundationApi.Startup();
            reader = CreateReader(fullPath);
            if (reader.GetPresentationAttribute(MediaFoundationInterop.MF_SOURCE_READER_MEDIASOURCE, MediaFoundationAttributes.MF_PD_DURATION, variant) != 0) return null;
            var hundredNanoseconds = Convert.ToInt64(Marshal.PtrToStructure<PropVariant>(variant).Value);
            return hundredNanoseconds > 0 ? hundredNanoseconds / 1e7 : null;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            PropVariant.Clear(variant);
            Marshal.FreeHGlobal(variant);
            if (reader != null) Release(reader);
        }
    }



    // a COM object let go (Windows-only, like the app)
    private static void Release(object com)
    {
        if (OperatingSystem.IsWindows()) Marshal.ReleaseComObject(com);
    }



    private static IMFSourceReader CreateReader(string fullPath)
    {
        MFCreateSourceReaderFromURL(fullPath, IntPtr.Zero, out var reader);
        return reader;
    }



    [DllImport("mfreadwrite.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attributes, out IMFSourceReader reader);



    // a .webm's length from its own header (Segment > Info > Duration × TimecodeScale), null if it has none
    private static double? WebmLength(string fullPath)
    {
        try
        {
            using var file = File.OpenRead(fullPath);
            var segment = Find(file, file.Length, 0x18538067);
            if (segment is not { } segmentEnd) return null;
            var info = Find(file, segmentEnd, 0x1549A966);
            if (info is not { } infoEnd) return null;

            double scale = 1_000_000, duration = -1;
            while (file.Position < infoEnd && ReadId(file) is { } id && ReadSize(file) is { } size)
            {
                var next = file.Position + size;
                if (id == 0x2AD7B1) scale = ReadUInt(file, (int)size);
                else if (id == 0x4489) duration = ReadFloat(file, (int)size);
                file.Position = next;
            }
            return duration > 0 ? duration * scale / 1e9 : null;
        }
        catch (Exception)
        {
            return null;
        }
    }



    // the element with that id among the ones from here to end (stopping at the first Cluster: the header's over), left
    // positioned at its content; gives where it ends
    private static long? Find(Stream file, long end, long wanted)
    {
        while (file.Position < end && ReadId(file) is { } id && ReadSize(file) is { } size)
        {
            var contentEnd = size == long.MaxValue ? end : Math.Min(end, file.Position + size);
            if (id == wanted) return contentEnd;
            if (id == 0x1F43B675) return null;
            file.Position = contentEnd;
        }
        return null;
    }



    // an element's id: its length marker kept
    private static long? ReadId(Stream file)
    {
        var first = file.ReadByte();
        if (first <= 0) return null;
        var length = 1;
        while (length <= 4 && (first & (0x80 >> (length - 1))) == 0) length++;
        if (length > 4) return null;

        long id = first;
        for (var i = 1; i < length; i++) id = (id << 8) | (uint)file.ReadByte();
        return id;
    }



    // an element's size: its length marker taken off, long.MaxValue for "unknown" (all ones)
    private static long? ReadSize(Stream file)
    {
        var first = file.ReadByte();
        if (first <= 0) return null;
        var length = 1;
        while (length <= 8 && (first & (0x80 >> (length - 1))) == 0) length++;
        if (length > 8) return null;

        long size = first & (0xFF >> length);
        var allOnes = size == (0xFF >> length);
        for (var i = 1; i < length; i++)
        {
            var b = file.ReadByte();
            allOnes &= b == 0xFF;
            size = (size << 8) | (uint)b;
        }
        return allOnes ? long.MaxValue : size;
    }



    private static double ReadUInt(Stream file, int size)
    {
        ulong value = 0;
        for (var i = 0; i < size; i++) value = (value << 8) | (uint)file.ReadByte();
        return value;
    }



    private static double ReadFloat(Stream file, int size)
    {
        var bytes = new byte[size];
        file.ReadExactly(bytes);
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        return size == 4 ? BitConverter.ToSingle(bytes) : size == 8 ? BitConverter.ToDouble(bytes) : -1;
    }
}



// an alert's sound, faded with its picture (the same curve the page draws with) at its volume, ending with it
public sealed class AlertFade(ISampleProvider source, AlertRun run, float volume) : ISampleProvider
{
    private long _frames; // read so far, per channel

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var channels = WaveFormat.Channels;
        var rate = (double)WaveFormat.SampleRate;
        var left = (long)Math.Max(0, (run.Length * rate - _frames) * channels);
        var read = source.Read(buffer, offset, (int)Math.Min(count, left - left % channels));

        for (var i = 0; i < read; i += channels)
        {
            var gain = volume * (float)run.AlphaAt((_frames + i / channels) / rate);
            for (var c = 0; c < channels && i + c < read; c++) buffer[offset + i + c] *= gain;
        }
        _frames += read / channels;
        return read;
    }
}
