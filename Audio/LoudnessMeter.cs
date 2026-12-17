using NAudio.Wave;

namespace Claudio.Audio;

/// <summary>
/// Measures how loud a track is, so "Even out volume" can play every track at about the same level.
/// Key and BPM are not analysed here: CLAUDIO reads them from the tags (e.g. written by Mixed In Key).
/// </summary>
public static class LoudnessMeter
{
    /// <summary>Average power of the louder 60 % of 100 ms blocks, in dBFS (a full-scale sine is -3 dB).
    /// Null if the file can't be read or the work was cancelled.</summary>
    public static double? Measure(string path, CancellationToken token)
    {
        WaveStream? stream = null;
        try
        {
            var (s, samples) = AudioReaderFactory.Open(path);
            stream = s;
            int sr = samples.WaveFormat.SampleRate, ch = samples.WaveFormat.Channels;
            var buf = new float[sr * ch / 5];
            int block = sr / 10, blockN = 0;
            double blockSum = 0;
            var blocks = new List<double>();
            int read;
            while ((read = samples.Read(buf, 0, buf.Length)) > 0)
            {
                if (token.IsCancellationRequested) return null;
                for (int i = 0; i + ch - 1 < read; i += ch)
                {
                    float m = 0;
                    for (int c = 0; c < ch; c++) m += buf[i + c];
                    m /= ch;
                    blockSum += m * m;
                    if (++blockN == block) { blocks.Add(blockSum / block); blockSum = 0; blockN = 0; }
                }
            }
            var loud = blocks.Where(b => b > 1e-7).OrderByDescending(b => b).ToList();
            if (loud.Count < 20) return null;
            double mean = loud.Take(Math.Max(1, (int)(loud.Count * 0.6))).Average();
            return Math.Round(10 * Math.Log10(Math.Max(mean, 1e-10)), 2);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return null;
        }
        finally { stream?.Dispose(); }
    }
}
