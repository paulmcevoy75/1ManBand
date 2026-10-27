
namespace OneManBand.Core;

public sealed class MonitorMix
{
    public required int SampleRate { get; init; }
    public required int Channels { get; init; }
    public required long StartSample { get; init; }
    public required float[] Data { get; init; }
    public long Length => Data.LongLength / Channels;

    public static MonitorMix Build(Project p, Take? exclude, bool metronome, bool includeTone)
    {
        int sr = p.SampleRate;
        int ch = Math.Max(p.OutputChannels, 2);
        long preRoll = (long)Math.Round(p.PreRollSec * sr);
        long duration = (long)Math.Round(p.DurationSec * sr);
        long total = preRoll + duration;
        var data = new float[total * ch];

        foreach (var t in p.Takes)
        {
            if (t == exclude || t.Muted || !t.HasAudio) continue;
            var samples = WavIO.Read(t.AudioPath!, sr, ch);
            double gain = Math.Pow(10, t.GainDb / 20.0);
            long offset = preRoll;
            long count = Math.Min(samples.LongLength, (total - offset) * ch);
            for (long i = 0; i < count; i++)
                data[offset * ch + i] += (float)(samples[i] * gain);
        }

        if (metronome)
        {
            var click = RenderClick(sr, 1400, 0.012);
            var accent = RenderClick(sr, 1900, 0.014);
            double spb = 60.0 / Math.Max(1, p.Bpm);
            long beatSamples = (long)Math.Round(spb * sr);
            for (long pos = 0, beat = 0; pos < duration; pos += beatSamples, beat++)
            {
                bool acc = beat % Math.Max(1, p.BeatsPerBar) == 0;
                var src = acc ? accent : click;
                long start = preRoll + pos;
                for (int i = 0; i < src.Length && start + i < total; i++)
                {
                    data[(start + i) * ch + 0] += src[i];
                    if (ch > 1) data[(start + i) * ch + 1] += src[i];
                }
            }
        }

        if (includeTone)
        {
            var tone = SyncTone.Render(sr, p.Sync);
            long tonePos = (long)Math.Round(p.Sync.ToneOffsetInPreRollSec * sr);
            int toneCh = p.Sync.ToneChannel;
            if (toneCh < 2 || toneCh + 1 >= ch)
                throw new InvalidOperationException("Sync tone needs a dedicated pair outside the first two output channels. With the default ToneChannel = 2, set OutputChannels to at least 4.");
            for (int i = 0; i < tone.Length && tonePos + i < total; i++)
            {
                data[(tonePos + i) * ch + toneCh] += tone[i];
                if (toneCh + 1 < ch) data[(tonePos + i) * ch + toneCh + 1] += tone[i];
            }
        }

        return new MonitorMix { SampleRate = sr, Channels = ch, StartSample = -preRoll, Data = data };
    }

    private static float[] RenderClick(int sr, double freq, double durSec)
    {
        int n = (int)(durSec * sr);
        var buf = new float[n];
        int fade = Math.Max(1, n / 4);
        for (int i = 0; i < n; i++)
        {
            double env = i < fade ? 0.5 - 0.5 * Math.Cos(Math.PI * i / fade)
                                  : 0.5 + 0.5 * Math.Cos(Math.PI * (i - fade) / (n - fade));
            buf[i] = (float)(0.5 * env * Math.Sin(2 * Math.PI * freq * i / sr));
        }
        return buf;
    }
}


