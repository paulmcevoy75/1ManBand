
namespace OneManBand.Core;

public static class CrossCorrelator
{
    public static (int Lag, double Peak) FindLag(float[] template, float[] search, int minLag, int maxLag)
    {
        int N = template.Length, M = search.Length;
        if (N == 0 || M == 0 || N > M) return (-1, 0);

        int fftSize = 1;
        while (fftSize < N + M - 1) fftSize <<= 1;

        var tRe = new double[fftSize]; var tIm = new double[fftSize];
        var sRe = new double[fftSize]; var sIm = new double[fftSize];
        for (int i = 0; i < N; i++) tRe[i] = template[i];
        for (int i = 0; i < M; i++) sRe[i] = search[i];

        Fft(tRe, tIm, false); Fft(sRe, sIm, false);

        var rRe = new double[fftSize]; var rIm = new double[fftSize];
        for (int i = 0; i < fftSize; i++)
        {
            rRe[i] = sRe[i] * tRe[i] + sIm[i] * tIm[i];
            rIm[i] = sIm[i] * tRe[i] - sRe[i] * tIm[i];
        }
        for (int i = 0; i < fftSize; i++)
        {
            double mag = Math.Sqrt(rRe[i] * rRe[i] + rIm[i] * rIm[i]);
            if (mag > 1e-12) { rRe[i] /= mag; rIm[i] /= mag; }
        }
        Fft(rRe, rIm, true);

        int lo = Math.Max(0, minLag);
        int hi = Math.Min(M - N, maxLag);
        if (lo > hi) return (-1, 0);

        double peak = double.NegativeInfinity;
        int peakIdx = -1;
        for (int lag = lo; lag <= hi; lag++)
        {
            int idx = lag < 0 ? lag + fftSize : lag;
            double val = rRe[idx];
            if (val > peak) { peak = val; peakIdx = lag; }
        }
        return (peakIdx, peak);
    }

    private static void Fft(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        if (n <= 1) return;
        for (int i = 0, j = 0; i < n; i++)
        {
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            int bit = n >> 1;
            while (j >= bit) { j -= bit; bit >>= 1; }
            j += bit;
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
            double wRe = Math.Cos(ang), wIm = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double curRe = 1, curIm = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int u = i + j, v = i + j + len / 2;
                    double vr = re[v] * curRe - im[v] * curIm;
                    double vi = re[v] * curIm + im[v] * curRe;
                    re[v] = re[u] - vr; im[v] = im[u] - vi;
                    re[u] += vr; im[u] += vi;
                    double nRe = curRe * wRe - curIm * wIm;
                    curIm = curRe * wIm + curIm * wRe;
                    curRe = nRe;
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }
}
