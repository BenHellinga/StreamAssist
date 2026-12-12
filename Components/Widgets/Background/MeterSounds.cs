using System;
using System.IO;
using NAudio.Wave;

namespace StreamAssist.Components.Widgets.Background;



// a meter's built-in alarm, made here rather than shipped as a file: a deep klaxon in a concrete bunker, sounding for half
// a second then quiet for half (the page flashes its text in step), looped while the meter is full. The room's echo runs
// on into the quiet half
public static class MeterSounds
{
    // constants



    private const int Rate = 44100;
    public const double CycleSeconds = 1.0;
    private const double HornSeconds = 0.5;



    // private



    private static readonly Lazy<byte[]> AlarmSamples = new(MakeAlarm);



    // public api



    public static WaveStream Alarm() => new RawSourceWaveStream(new MemoryStream(AlarmSamples.Value), new WaveFormat(Rate, 16, 1));



    // helpers



    // a few seconds of the horn through the room, keeping the last one: its echo from the ones before is in it, so it
    // loops with no seam
    private static byte[] MakeAlarm()
    {
        var cycle = (int)(CycleSeconds * Rate);
        const int cycles = 4;
        var dry = new double[cycle * cycles];
        for (var i = 0; i < dry.Length; i++) dry[i] = Horn((double)(i % cycle) / Rate);

        // the horn's throat (a lift around 420 Hz) and a dark top end (what's heard down a corridor)
        dry = Biquad(dry, Peak(420, 1.0, 6));
        dry = Biquad(dry, LowPass(1900, 0.7));
        var wet = Room(dry);

        var mixed = new double[cycle];
        for (var i = 0; i < cycle; i++) mixed[i] = dry[cycle * (cycles - 1) + i] * 0.8 + wet[cycle * (cycles - 1) + i] * 0.35;
        var peak = 0.0;
        foreach (var x in mixed) peak = Math.Max(peak, Math.Abs(x));

        var bytes = new byte[cycle * 2];
        for (var i = 0; i < cycle; i++)
        {
            var sample = (short)(mixed[i] / peak * short.MaxValue * 0.85);
            bytes[i * 2] = (byte)sample;
            bytes[i * 2 + 1] = (byte)(sample >> 8);
        }
        return bytes;
    }



    // the horn at t seconds into its cycle: a low buzzy square wave and a fifth a little out of tune with it (it beats,
    // which sounds wrong on purpose) over a sub octave, driven hard. A motor-driven horn sags as it starts and wobbles a
    // little, so its pitch does too
    private static double Horn(double t)
    {
        if (t >= HornSeconds) return 0;

        var envelope = Math.Min(1, t / 0.03) * Math.Min(1, (HornSeconds - t) / 0.06);
        const double wobble = 0.005, rate = 2 * Math.PI * 6, sag = 0.06, sagTime = 0.05;
        var time = t + wobble * (1 - Math.Cos(rate * t)) / rate - sag * sagTime * (1 - Math.Exp(-t / sagTime)); // the pitch, added up
        var tone = Square(time, 98) * 0.9 + Square(time, 148) * 0.55 + Math.Sin(2 * Math.PI * 49 * time) * 0.6;
        return Math.Tanh(tone * 2.2) * envelope;
    }



    // a square wave made of its odd harmonics up to 8 kHz (a plain one aliases into a harsh whine)
    private static double Square(double t, double frequency)
    {
        var sum = 0.0;
        for (var n = 1; n * frequency < 8000; n += 2) sum += Math.Sin(2 * Math.PI * n * frequency * t) / n;
        return sum * 0.8;
    }



    // a big hard room: a slap back off the far wall, then four echoing paths (long, losing their highs each time round)
    // smeared by two all-pass filters (Schroeder's reverb)
    private static double[] Room(double[] dry)
    {
        var slap = (int)(0.18 * Rate);
        var input = new double[dry.Length];
        for (var i = 0; i < dry.Length; i++) input[i] = dry[i] + (i >= slap ? dry[i - slap] * 0.35 : 0);

        var wet = new double[dry.Length];
        foreach (var ms in new[] { 50.3, 56.7, 61.1, 68.9 })
        {
            var delay = (int)(ms / 1000 * Rate);
            var line = new double[dry.Length];
            var damped = 0.0;
            for (var i = 0; i < dry.Length; i++)
            {
                var back = i >= delay ? line[i - delay] : 0;
                damped = back * 0.7 + damped * 0.3;
                line[i] = input[i] + damped * 0.8;
                wet[i] += back * 0.25;
            }
        }
        foreach (var ms in new[] { 12.6, 4.2 })
        {
            var delay = (int)(ms / 1000 * Rate);
            var output = new double[dry.Length];
            for (var i = 0; i < dry.Length; i++)
            {
                var back = i >= delay ? output[i - delay] : 0;
                var before = i >= delay ? wet[i - delay] : 0;
                output[i] = -0.6 * wet[i] + before + 0.6 * back;
            }
            wet = output;
        }
        return wet;
    }



    // a filter's coefficients (b0, b1, b2, a1, a2, divided by a0), from the Audio EQ Cookbook
    private static (double, double, double, double, double) LowPass(double frequency, double q)
    {
        var w = 2 * Math.PI * frequency / Rate;
        var alpha = Math.Sin(w) / (2 * q);
        var a0 = 1 + alpha;
        return ((1 - Math.Cos(w)) / 2 / a0, (1 - Math.Cos(w)) / a0, (1 - Math.Cos(w)) / 2 / a0, -2 * Math.Cos(w) / a0, (1 - alpha) / a0);
    }



    private static (double, double, double, double, double) Peak(double frequency, double q, double gainDb)
    {
        var w = 2 * Math.PI * frequency / Rate;
        var alpha = Math.Sin(w) / (2 * q);
        var a = Math.Pow(10, gainDb / 40);
        var a0 = 1 + alpha / a;
        return ((1 + alpha * a) / a0, -2 * Math.Cos(w) / a0, (1 - alpha * a) / a0, -2 * Math.Cos(w) / a0, (1 - alpha / a) / a0);
    }



    private static double[] Biquad(double[] x, (double B0, double B1, double B2, double A1, double A2) c)
    {
        var y = new double[x.Length];
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (var i = 0; i < x.Length; i++)
        {
            y[i] = c.B0 * x[i] + c.B1 * x1 + c.B2 * x2 - c.A1 * y1 - c.A2 * y2;
            (x2, x1, y2, y1) = (x1, x[i], y1, y[i]);
        }
        return y;
    }
}



// a sound played over and over (from its start again each time it ends) until it's stopped. An empty one ends
public sealed class LoopSamples : ISampleProvider
{
    private readonly WaveStream _wave;
    private readonly ISampleProvider _samples;



    public LoopSamples(WaveStream wave)
    {
        _wave = wave;
        _samples = wave.ToSampleProvider();
    }



    public WaveFormat WaveFormat => _samples.WaveFormat;



    public int Read(float[] buffer, int offset, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = _samples.Read(buffer, offset + total, count - total);
            if (read > 0)
            {
                total += read;
                continue;
            }

            if (_wave.Position == 0) break; // nothing in it
            _wave.Position = 0;
        }
        return total;
    }
}
