
namespace OneManBand.Core;

public readonly record struct DriftResult(bool Valid, double Speed, double Confidence, string Reason);

public static class DriftEstimator
{
    public static DriftResult Calibrate(Project p, float[] camAudio, float[] compAudio, Action<string>? log = null)
    {
        int sr = p.SampleRate;
        double camDur = (double)camAudio.Length / sr;
        double compDur = (double)compAudio.Length / sr;

        var tone = SyncDetector.Detect(camAudio, sr, p.Sync);
        if (!tone.Found) return new DriftResult(false, 1.0, 0, "tone not found");

        double T_tone = -p.PreRollSec + p.Sync.ToneOffsetInPreRollSec;
        double c0 = T_tone - tone.ToneTimeSec;

        const double maxDrift = 0.5;
        double toneEnd = tone.ToneTimeSec + p.Sync.ToneDurationSec + 0.5;
        double w = Math.Min(8.0, camDur * 0.15);
        if (w < 1.0) return new DriftResult(false, 1.0, 0, "take too short (window)");

        double lo = Math.Max(toneEnd, -c0 + maxDrift + 0.1);
        double hi = Math.Min(camDur - w, compDur - c0 - maxDrift - w - 0.1);
        if (hi - lo < 2 * w + 1.0) return new DriftResult(false, 1.0, 0, "take too short (span)");

        double a = lo, b = hi - w;
        var (La, confA) = LagAt(camAudio, compAudio, a, w, c0, maxDrift, sr);
        var (Lb, confB) = LagAt(camAudio, compAudio, b, w, c0, maxDrift, sr);
        if (double.IsNaN(La) || double.IsNaN(Lb)) return new DriftResult(false, 1.0, 0, "cross-correlation failed");

        double s = 1.0 + (Lb - La) / (b - a);
        if (Math.Abs(s - 1.0) > 0.01) return new DriftResult(false, 1.0, 0, $"drift {s:F5} out of range");

        double conf = Math.Min(confA, confB);
        log?.Invoke($"  windows at {a:0.0}s / {b:0.0}s: lags {La * 1000:0.0}ms / {Lb * 1000:0.0}ms (conf {confA:0.00} / {confB:0.00})");
        return new DriftResult(true, s, conf, "ok");
    }

    private static (double Lag, double Conf) LagAt(
        float[] cam, float[] comp, double windowStart, double windowLen,
        double cHint, double maxDrift, int sr)
    {
        int a = (int)(windowStart * sr);
        int w = (int)(windowLen * sr);
        if (a < 0 || a + w > cam.Length) return (double.NaN, 0);

        var template = new float[w];
        Array.Copy(cam, a, template, 0, w);

        int minLag = (int)((cHint - maxDrift) * sr);
        int maxLag = (int)((cHint + maxDrift) * sr);
        int searchStart = a + minLag;
        int searchLen = (maxLag - minLag) + w;
        if (searchStart < 0) { searchLen += searchStart; searchStart = 0; }
        if (searchStart + searchLen > comp.Length) searchLen = comp.Length - searchStart;
        if (searchLen <= w) return (double.NaN, 0);

        var search = new float[searchLen];
        Array.Copy(comp, searchStart, search, 0, searchLen);

        var (k, peak) = CrossCorrelator.FindLag(template, search, 0, searchLen - w);
        if (k < 0) return (double.NaN, 0);
        int lagSamples = searchStart + k - a;
        return ((double)lagSamples / sr, peak);
    }
}
