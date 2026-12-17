namespace Claudio.Audio;

public enum WaveformStyle { Classic, Scope, Spectrum, Rgb, Bars }

/// <summary>
/// Waveform analysis of one track, filled progressively by the analyzer.
/// Overview layer: 150 bins/s with peak, RMS and 3 frequency bands (cached on disk).
/// Detail layer: 4410 bins/s with the signed min/max of the mono signal (kept in memory only).
/// </summary>
public sealed class WaveformData
{
    public const int BinsPerSecond = 150;
    public const int DetailPerSecond = 4410;
    public const double DetailRatio = DetailPerSecond / (double)BinsPerSecond;

    public float[] Peaks, Rms, BandLow, BandMid, BandHigh;
    volatile int count;
    public int Count => count;
    public int TotalBins { get; private set; }
    public float Max { get; private set; } = 1e-4f;
    public float MaxLow { get; private set; } = 1e-4f;
    public float MaxMid { get; private set; } = 1e-4f;
    public float MaxHigh { get; private set; } = 1e-4f;
    public volatile bool Complete;
    public volatile bool Failed;

    public short[] DetailMin = Array.Empty<short>();
    public short[] DetailMax = Array.Empty<short>();
    volatile int detailCount;
    public int DetailCount => detailCount;
    public int DetailMaxAbs { get; private set; } = 1;
    public volatile bool DetailComplete;

    /// <summary>Beat grid in bins (period &lt;= 0 means no grid).</summary>
    public double GridPeriod { get; private set; }
    public double GridOffset { get; private set; }

    public WaveformData(double seconds)
    {
        TotalBins = Math.Max(1, (int)Math.Ceiling(seconds * BinsPerSecond));
        int n = TotalBins + BinsPerSecond;
        Peaks = new float[n]; Rms = new float[n];
        BandLow = new float[n]; BandMid = new float[n]; BandHigh = new float[n];
    }

    public void Set(int i, float peak, float rms, float low, float mid, float high)
    {
        if (i >= Peaks.Length || i >= BandHigh.Length)
        {
            int n = Peaks.Length * 3 / 2 + BinsPerSecond;
            BandHigh = Grow(BandHigh, n); BandMid = Grow(BandMid, n); BandLow = Grow(BandLow, n);
            Rms = Grow(Rms, n); Peaks = Grow(Peaks, n);
        }
        Peaks[i] = peak; Rms[i] = rms; BandLow[i] = low; BandMid[i] = mid; BandHigh[i] = high;
        if (peak > Max) Max = peak;
        if (low > MaxLow) MaxLow = low;
        if (mid > MaxMid) MaxMid = mid;
        if (high > MaxHigh) MaxHigh = high;
        count = i + 1;
    }

    static T[] Grow<T>(T[] a, int n)
    {
        var b = new T[n];
        Array.Copy(a, b, a.Length);
        return b;
    }

    public void Finish(int finalCount)
    {
        count = finalCount;
        if (finalCount > 0) TotalBins = finalCount;
    }

    public void LoadFrom(byte[] peaks, byte[] rms, byte[] low, byte[] mid, byte[] high)
    {
        int n = peaks.Length;
        var p = new float[n]; var r = new float[n]; var l = new float[n]; var m = new float[n]; var h = new float[n];
        for (int i = 0; i < n; i++)
        {
            p[i] = peaks[i] / 255f; r[i] = rms[i] / 255f;
            l[i] = low[i] / 255f; m[i] = mid[i] / 255f; h[i] = high[i] / 255f;
        }
        BandHigh = h; BandMid = m; BandLow = l; Rms = r; Peaks = p;
        Max = MaxLow = MaxMid = MaxHigh = 1f;
        TotalBins = Math.Max(1, n);
        count = n;
    }

    public void InitDetail(double seconds)
    {
        int n = (int)Math.Ceiling(Math.Max(1, seconds) * DetailPerSecond) + DetailPerSecond;
        DetailMin = new short[n];
        DetailMax = new short[n];
    }

    public void SetDetail(int i, short min, short max)
    {
        if (i >= DetailMin.Length || i >= DetailMax.Length)
        {
            int n = DetailMin.Length * 3 / 2 + DetailPerSecond;
            DetailMax = Grow(DetailMax, n);
            DetailMin = Grow(DetailMin, n);
        }
        DetailMin[i] = min;
        DetailMax[i] = max;
        int abs = Math.Max(-min, max);
        if (abs > DetailMaxAbs) DetailMaxAbs = abs;
        detailCount = i + 1;
    }

    /// <summary>Finds where the beats sit, using the BPM tag and the loudness onsets.</summary>
    public void ComputeGrid(double bpm)
    {
        if (bpm < 40 || bpm > 300 || count < BinsPerSecond * 4) return;
        double period = BinsPerSecond * 60.0 / bpm;
        int n = Math.Min(count, BandLow.Length);
        // Bass onsets find the kick drum better than overall loudness.
        var onset = new float[n];
        for (int i = 1; i < n; i++) onset[i] = Math.Max(0, BandLow[i] - BandLow[i - 1]) + 0.3f * Math.Max(0, Rms[i] - Rms[i - 1]);

        double best = 0, bestScore = -1;
        for (double phase = 0; phase < period; phase += 0.5)
        {
            double score = 0;
            for (double p = phase; p < n - 1; p += period)
            {
                int i = (int)p;
                score += onset[i] + onset[i + 1];
            }
            if (score > bestScore) { bestScore = score; best = phase; }
        }
        GridOffset = best;
        GridPeriod = period;
    }
}
