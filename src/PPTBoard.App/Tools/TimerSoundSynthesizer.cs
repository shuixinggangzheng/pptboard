using System.IO;
using System.Runtime.InteropServices;

namespace PPTBoard.App.Tools;

/// <summary>
/// Pure C# PCM WAV tone synthesizer for classroom timer countdown beeps and finish alarm.
/// Uses WinMM PlaySound(SND_MEMORY | SND_ASYNC | SND_NODEFAULT) so it never triggers Windows system sounds.
/// </summary>
public static class TimerSoundSynthesizer
{
    private const int SampleRate = 44100;
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    private static readonly byte[] CountdownBeepWav = BuildCountdownBeepWav();
    private static readonly byte[] FinishAlarmWav = BuildFinishAlarmWav();

    private static readonly GCHandle CountdownHandle = GCHandle.Alloc(CountdownBeepWav, GCHandleType.Pinned);
    private static readonly GCHandle FinishHandle = GCHandle.Alloc(FinishAlarmWav, GCHandleType.Pinned);

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern bool PlaySound(nint pszSound, nint hmod, uint fdwSound);

    public static int CountdownBeepByteCount => CountdownBeepWav.Length;
    public static int FinishAlarmByteCount => FinishAlarmWav.Length;

    /// <summary>Short crisp electronic buzzer beep played at 3s, 2s, 1s remaining.</summary>
    public static void PlayCountdownBeep()
    {
        try
        {
            PlaySound(CountdownHandle.AddrOfPinnedObject(), 0, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch
        {
            // Ignore audio device errors on headless / muted hosts.
        }
    }

    /// <summary>Distinctive classroom buzzer alarm played when countdown hits 00:00.</summary>
    public static void PlayFinishAlarm()
    {
        try
        {
            PlaySound(FinishHandle.AddrOfPinnedObject(), 0, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch
        {
            // Ignore audio device errors on headless / muted hosts.
        }
    }

    private static byte[] BuildCountdownBeepWav()
    {
        // Crisp 150ms electronic buzzer at 960 Hz with subtle 2nd & 3rd harmonics for classroom clarity.
        double durationSec = 0.15;
        int samples = (int)(SampleRate * durationSec);
        var pcm = new short[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / SampleRate;
            double env = SmoothEnvelope(t, durationSec, attack: 0.008, release: 0.035);
            double wave =
                0.68 * Math.Sin(2.0 * Math.PI * 960.0 * t) +
                0.22 * Math.Sin(2.0 * Math.PI * 1920.0 * t) +
                0.10 * Math.Sin(2.0 * Math.PI * 2880.0 * t);
            pcm[i] = ToPcm16(wave * env * 0.72);
        }
        return EncodeWav(pcm);
    }

    private static byte[] BuildFinishAlarmWav()
    {
        // 3-pulse ascending buzzer (0.00-0.14s @ 1046.5Hz, 0.18-0.32s @ 1318.5Hz, 0.36-0.78s @ 1568Hz)
        double totalSec = 0.80;
        int samples = (int)(SampleRate * totalSec);
        var pcm = new short[samples];
        (double Start, double Dur, double Freq)[] notes =
        [
            (0.00, 0.14, 1046.5),
            (0.18, 0.14, 1318.5),
            (0.36, 0.42, 1568.0)
        ];

        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / SampleRate;
            double sum = 0.0;
            foreach (var n in notes)
            {
                double local = t - n.Start;
                if (local < 0 || local >= n.Dur)
                    continue;
                double env = SmoothEnvelope(local, n.Dur, attack: 0.008, release: 0.045);
                double tone =
                    0.66 * Math.Sin(2.0 * Math.PI * n.Freq * local) +
                    0.24 * Math.Sin(2.0 * Math.PI * n.Freq * 2.0 * local) +
                    0.10 * Math.Sin(2.0 * Math.PI * n.Freq * 3.0 * local);
                sum += tone * env;
            }
            pcm[i] = ToPcm16(sum * 0.76);
        }
        return EncodeWav(pcm);
    }

    private static double SmoothEnvelope(double t, double dur, double attack, double release)
    {
        double a = t < attack ? t / attack : 1.0;
        double rem = dur - t;
        double r = rem < release ? Math.Max(0.0, rem / release) : 1.0;
        return a * r;
    }

    private static short ToPcm16(double v) =>
        (short)Math.Clamp((int)Math.Round(v * short.MaxValue), short.MinValue, short.MaxValue);

    private static byte[] EncodeWav(short[] pcm)
    {
        int dataBytes = pcm.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);               // PCM chunk size
        bw.Write((short)1);         // PCM format
        bw.Write((short)1);         // Mono
        bw.Write(SampleRate);
        bw.Write(SampleRate * 2);   // Byte rate
        bw.Write((short)2);         // Block align
        bw.Write((short)16);        // Bits per sample
        bw.Write("data"u8);
        bw.Write(dataBytes);
        for (int i = 0; i < pcm.Length; i++)
            bw.Write(pcm[i]);

        return ms.ToArray();
    }
}