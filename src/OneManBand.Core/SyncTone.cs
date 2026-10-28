
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace OneManBand.Core;

public readonly record struct SyncResult(bool Found, double ToneTimeSec, double Confidence)
{
    public static SyncResult NotFound => new(false, -1, 0);
}

public static class SyncTone
{
    public static float[] Render(int sampleRate, SyncSettings s)
    {
        int n = Math.Max(1, (int)Math.Round(s.ToneDurationSec * sampleRate));
        var buf = new float[n];
        double amp = Math.Pow(10, s.ToneLevelDb / 20.0);
        int fade = Math.Max(1, (int)(0.006 * sampleRate));
        double phase = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / sampleRate;
            double f = s.ToneStartHz + (s.ToneEndHz - s.ToneStartHz) * (t / s.ToneDurationSec);
            phase += 2 * Math.PI * f / sampleRate;
            double env = 1.0;
            if (i < fade) env = 0.5 - 0.5 * Math.Cos(Math.PI * i / fade);
            else if (i >= n - fade) env = 0.5 - 0.5 * Math.Cos(Math.PI * (n - i) / fade);
            buf[i] = (float)(amp * env * Math.Sin(phase));
        }
        return buf;
    }
}

public static class SyncDetector
{
    private const int Decimation = 8;
    private const double MinScore = 0.30;

    public static SyncResult Detect(float[] mono, int sampleRate, SyncSettings s)
    {
        if (sampleRate % Decimation != 0)
            throw new ArgumentException($"Sample rate must be divisible by {Decimation}");

        int taps = 8 * Decimation;
        var h = Dsp.DesignLowPass(taps, 0.40 / Decimation);
        var sig = Dsp.Decimate(mono, h, Decimation);

        var tone = SyncTone.Render(sampleRate, s);
        int pad = 2 * taps;
        var padded = new float[tone.Length + 2 * pad];
        Array.Copy(tone, 0, padded, pad, tone.Length);
        var tmpl = Dsp.Decimate(padded, h, Decimation);
        int shift = pad / Decimation;

        int L = tmpl.Length, N = sig.Length;
        if (N <= L) return SyncResult.NotFound;

        double tEnergy = 0;
        for (int i = 0; i < L; i++) tEnergy += (double)tmpl[i] * tmpl[i];
        double tNorm = Math.Sqrt(tEnergy);
        if (tNorm < 1e-9) return SyncResult.NotFound;

        var prefix = new double[N + 1];
        for (int i = 0; i < N; i++) prefix[i + 1] = prefix[i] + (double)sig[i] * sig[i];

        double best = double.NegativeInfinity;
        int bestI = -1;
        for (int i = 0; i + L <= N; i += 2)
        {
            double dot = 0;
            for (int j = 0; j < L; j++) dot += (double)sig[i + j] * tmpl[j];
            double e = prefix[i + L] - prefix[i];
            if (e < 1e-12) continue;
            double score = dot / (Math.Sqrt(e) * tNorm);
            if (score > best) { best = score; bestI = i; }
        }
        if (bestI < 0 || best < MinScore) return SyncResult.NotFound;

        int lo = Math.Max(0, bestI - 2), hi = Math.Min(N - L, bestI + 2);
        for (int i = lo; i <= hi; i++)
        {
            double dot = 0;
            for (int j = 0; j < L; j++) dot += (double)sig[i + j] * tmpl[j];
            double e = prefix[i + L] - prefix[i];
            if (e < 1e-12) continue;
            double score = dot / (Math.Sqrt(e) * tNorm);
            if (score > best) { best = score; bestI = i; }
        }

        long sampleIndex = (long)(bestI + shift) * Decimation;
        return new SyncResult(true, (double)sampleIndex / sampleRate, best);
    }
}

internal static class Dsp
{
    public static float[] DesignLowPass(int taps, double cutoff)
    {
        var h = new double[taps];
        int m = taps / 2;
        double sum = 0;
        for (int i = 0; i < taps; i++)
        {
            int k = i - m;
            double sinc = k == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * k) / (Math.PI * k);
            double w = 0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (taps - 1));
            h[i] = sinc * w;
            sum += h[i];
        }
        var result = new float[taps];
        for (int i = 0; i < taps; i++) result[i] = (float)(h[i] / sum);
        return result;
    }

    public static float[] Decimate(float[] x, float[] h, int factor)
    {
        int taps = h.Length, m = taps / 2;
        int outLen = (x.Length + factor - 1) / factor;
        var y = new float[outLen];
        for (int n = 0; n < outLen; n++)
        {
            int center = n * factor;
            double acc = 0;
            for (int k = 0; k < taps; k++)
            {
                int idx = center + k - m;
                if ((uint)idx < (uint)x.Length) acc += (double)x[idx] * h[k];
            }
            y[n] = (float)acc;
        }
        return y;
    }
}

public static class WavIO
{
    public static float[] Read(string path, int targetRate, int targetChannels)
    {
        if (targetRate <= 0) throw new ArgumentOutOfRangeException(nameof(targetRate));
        if (targetChannels <= 0) throw new ArgumentOutOfRangeException(nameof(targetChannels));

        using var reader = new WaveFileReader(path);
        ISampleProvider waveSource = reader.ToSampleProvider();
        ISampleProvider source = waveSource;
        if (source.WaveFormat.SampleRate != targetRate)
            source = new WdlResamplingSampleProvider(source, targetRate);

        int sourceChannels = source.WaveFormat.Channels;
        int framesPerRead = Math.Max(1, targetRate);
        var sourceBuffer = new float[framesPerRead * sourceChannels];
        var output = new List<float>();
        int read;
        while ((read = source.Read(sourceBuffer, 0, sourceBuffer.Length)) > 0)
        {
            int frames = read / sourceChannels;
            for (int frame = 0; frame < frames; frame++)
            {
                int sourceOffset = frame * sourceChannels;
                if (targetChannels == 1 && sourceChannels > 1)
                {
                    double sum = 0;
                    for (int channel = 0; channel < sourceChannels; channel++)
                        sum += sourceBuffer[sourceOffset + channel];
                    output.Add((float)(sum / sourceChannels));
                    continue;
                }

                for (int channel = 0; channel < targetChannels; channel++)
                {
                    float sample = 0;
                    if (channel < sourceChannels)
                        sample = sourceBuffer[sourceOffset + channel];
                    else if (sourceChannels == 1 && channel == 1)
                        sample = sourceBuffer[sourceOffset];
                    output.Add(sample);
                }
            }
        }
        return output.ToArray();
    }

    public static float[] ReadMono(string path, int sampleRate) => Read(path, sampleRate, 1);
}

