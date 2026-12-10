using System.IO;
using System.Media;

namespace GenPaintsClient.Core;

// all the sounds are generated from sine waves at startup so theres no wav files to ship.
// took way too long to get these sounding ok lol
public static class Sounds
{
    private const int Rate = 22050;
    private static readonly Lazy<SoundPlayer> _message = new(() => Make(Bell(new[] { (1174.66, 0.0), (1567.98, 0.11) }, 0.55)));
    private static readonly Lazy<SoundPlayer> _online = new(() => Make(Bell(new[] { (783.99, 0.0), (987.77, 0.09), (1174.66, 0.18), (1567.98, 0.27) }, 0.8)));
    private static readonly Lazy<SoundPlayer> _nudge = new(() => Make(Buzz(0.55)));

    public static bool Enabled { get; set; } = true;

    public static void Message() => Play(_message);
    public static void Online() => Play(_online);
    public static void Nudge() => Play(_nudge);

    private static void Play(Lazy<SoundPlayer> p)
    {
        if (!Enabled) return;
        p.Value.Play();
    }

    private static SoundPlayer Make(short[] samples)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, true))
        {
            int dataLen = samples.Length * 2;
            w.Write("RIFF"u8.ToArray()); w.Write(36 + dataLen); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(dataLen);
            foreach (var s in samples) w.Write(s);
        }
        ms.Position = 0;
        var player = new SoundPlayer(ms);
        player.Load();
        return player;
    }

    // bell = base note + a couple of slightly-off overtones that die out fast. thats basically it
    private static short[] Bell((double freq, double start)[] notes, double length)
    {
        int n = (int)(Rate * length);
        var buf = new double[n];
        foreach (var (f, start) in notes)
        {
            int s0 = (int)(start * Rate);
            for (int i = s0; i < n; i++)
            {
                double t = (i - s0) / (double)Rate;
                double attack = Math.Min(1.0, t / 0.004);
                double env = attack * Math.Exp(-t * 7.5);
                buf[i] += env * (0.60 * Math.Sin(2 * Math.PI * f * t)
                               + 0.22 * Math.Sin(2 * Math.PI * f * 2.01 * t) * Math.Exp(-t * 6)
                               + 0.10 * Math.Sin(2 * Math.PI * f * 3.02 * t) * Math.Exp(-t * 12));
            }
        }
        return Normalize(buf, 0.42);
    }

    private static short[] Buzz(double length)
    {
        int n = (int)(Rate * length);
        var buf = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate;
            double env = Math.Min(1, t / 0.02) * Math.Min(1, (length - t) / 0.08);
            double trem = 0.6 + 0.4 * Math.Sin(2 * Math.PI * 22 * t);
            double saw = 2 * ((t * 95) % 1) - 1;
            buf[i] = env * trem * (0.55 * saw + 0.45 * Math.Sin(2 * Math.PI * 190 * t));
        }
        return Normalize(buf, 0.35);
    }

    private static short[] Normalize(double[] buf, double gain)
    {
        double peak = buf.Max(Math.Abs);
        if (peak < 1e-9) peak = 1;
        return buf.Select(v => (short)(v / peak * gain * short.MaxValue)).ToArray();
    }
}
