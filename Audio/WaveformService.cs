using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Claudio.Services;

namespace Claudio.Audio;

/// <summary>Decodes a track on a low-priority thread into a <see cref="WaveformData"/>.
/// The overview layer is cached on disk so the next play is instant; the detail layer
/// is rebuilt in the background each time.</summary>
public sealed class WaveformService
{
    const uint Magic = 0x46574C43; // "CLWF"
    const int Version = 3;         // v2 added the 3 frequency bands, v3 steeper band filters

    CancellationTokenSource? cts;
    Thread? worker;

    public WaveformData Begin(string path, double seconds, double bpm, Action progress)
    {
        Cancel();
        var data = new WaveformData(seconds);
        var source = cts = new CancellationTokenSource();
        worker = new Thread(() => Run(path, data, bpm, progress, source.Token, useCache: true))
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "Waveform",
        };
        worker.Start();
        return data;
    }

    /// <summary>Analyzes a file on the calling thread (used for style previews).</summary>
    public static WaveformData AnalyzeNow(string path, double bpm)
    {
        double seconds;
        var (s, _) = AudioReaderFactory.Open(path);
        using (s) seconds = s.TotalTime.TotalSeconds;
        var data = new WaveformData(seconds);
        Run(path, data, bpm, () => { }, CancellationToken.None, useCache: false);
        return data;
    }

    public void Cancel()
    {
        cts?.Cancel();
        cts = null;
    }

    /// <summary>Cancels and waits until the file handle is released.</summary>
    public void CancelAndWait()
    {
        Cancel();
        worker?.Join(1500);
        worker = null;
    }

    static void Run(string path, WaveformData data, double bpm, Action progress, CancellationToken token, bool useCache)
    {
        string? cache = null;
        try
        {
            cache = useCache ? CachePath(path) : null;
            bool needOverview = !(cache != null && TryLoad(cache, data));
            if (!needOverview)
            {
                data.ComputeGrid(bpm);
                data.Complete = true;
                progress();
            }

            var (stream, samples) = AudioReaderFactory.Open(path);
            using (stream)
            {
                int ch = samples.WaveFormat.Channels;
                int sr = samples.WaveFormat.SampleRate;
                data.InitDetail(stream.TotalTime.TotalSeconds);
                double framesPerBin = sr / (double)WaveformData.BinsPerSecond;
                double framesPerDetail = sr / (double)WaveformData.DetailPerSecond;
                // Steep 4th-order (2 x Butterworth biquad) band split, so bass overtones don't leak
                // into the mids and melody harmonics don't leak into the highs:
                // bass < 200 Hz, mids 200 Hz - 3 kHz, highs > 3 kHz.
                var lowA = Biquad.LowPass(200, sr); var lowB = Biquad.LowPass(200, sr);
                var midHpA = Biquad.HighPass(200, sr); var midHpB = Biquad.HighPass(200, sr);
                var midLpA = Biquad.LowPass(3000, sr); var midLpB = Biquad.LowPass(3000, sr);
                var highA = Biquad.HighPass(3000, sr); var highB = Biquad.HighPass(3000, sr);

                var buf = new float[ch * 8192];
                double binEnd = framesPerBin, detailEnd = framesPerDetail;
                long frame = 0;
                float peak = 0, dMin = 1, dMax = -1;
                double sumSq = 0, sumLow = 0, sumMid = 0, sumHigh = 0;
                float invCh = 1f / ch;
                int n = 0, nm = 0, bin = 0, det = 0, read;
                var sw = Stopwatch.StartNew();

                while ((read = samples.Read(buf, 0, buf.Length)) > 0)
                {
                    if (token.IsCancellationRequested) return;
                    int frames = read / ch;
                    for (int f = 0; f < frames; f++)
                    {
                        int b = f * ch;
                        float mono = 0;
                        for (int c = 0; c < ch; c++)
                        {
                            float s = buf[b + c];
                            mono += s;
                            if (needOverview)
                            {
                                float a = s < 0 ? -s : s;
                                if (a > peak) peak = a;
                                sumSq += s * s;
                            }
                        }
                        mono *= invCh;
                        if (mono < dMin) dMin = mono;
                        if (mono > dMax) dMax = mono;
                        if (needOverview)
                        {
                            float low = lowB.Process(lowA.Process(mono));
                            float mid = midLpB.Process(midLpA.Process(midHpB.Process(midHpA.Process(mono))));
                            float high = highB.Process(highA.Process(mono));
                            sumLow += low * low; sumMid += mid * mid; sumHigh += high * high;
                            nm++;
                        }
                        n += ch;
                        frame++;
                        if (frame >= detailEnd)
                        {
                            data.SetDetail(det++, ToShort(dMin), ToShort(dMax));
                            dMin = 1; dMax = -1;
                            detailEnd += framesPerDetail;
                        }
                        if (frame >= binEnd)
                        {
                            if (needOverview)
                                data.Set(bin++, peak, (float)Math.Sqrt(sumSq / n),
                                    (float)Math.Sqrt(sumLow / nm), (float)Math.Sqrt(sumMid / nm), (float)Math.Sqrt(sumHigh / nm));
                            peak = 0; sumSq = sumLow = sumMid = sumHigh = 0; n = nm = 0;
                            binEnd += framesPerBin;
                        }
                    }
                    if (sw.ElapsedMilliseconds > 200) { sw.Restart(); progress(); }
                }
                if (dMax >= dMin) data.SetDetail(det++, ToShort(dMin), ToShort(dMax));
                if (needOverview)
                {
                    if (n > 0 && nm > 0)
                        data.Set(bin++, peak, (float)Math.Sqrt(sumSq / n),
                            (float)Math.Sqrt(sumLow / nm), (float)Math.Sqrt(sumMid / nm), (float)Math.Sqrt(sumHigh / nm));
                    data.Finish(bin);
                }
            }

            data.DetailComplete = true;
            if (needOverview)
            {
                data.ComputeGrid(bpm);
                data.Complete = true;
                if (cache != null) Save(cache, data);
            }
            progress();
        }
        catch (Exception)
        {
            if (token.IsCancellationRequested) return;
            data.Failed = true;
            progress();
        }
    }

    static short ToShort(float v) => (short)Math.Clamp(MathF.Round(v * 32767f), -32767f, 32767f);

    static string? CachePath(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        var key = $"{path.ToLowerInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(AppPaths.WaveformCache, hash + ".wf");
    }

    static bool TryLoad(string file, WaveformData data)
    {
        try
        {
            if (!File.Exists(file)) return false;
            using var br = new BinaryReader(File.OpenRead(file));
            if (br.ReadUInt32() != Magic || br.ReadInt32() != Version || br.ReadInt32() != WaveformData.BinsPerSecond) return false;
            int n = br.ReadInt32();
            if (n <= 0 || n > 50_000_000) return false;
            var arrays = new byte[5][];
            for (int k = 0; k < 5; k++)
            {
                arrays[k] = br.ReadBytes(n);
                if (arrays[k].Length != n) return false;
            }
            data.LoadFrom(arrays[0], arrays[1], arrays[2], arrays[3], arrays[4]);
            return true;
        }
        catch { return false; }
    }

    static void Save(string file, WaveformData data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            int n = data.Count;
            var p = Quantize(data.Peaks, n, data.Max);
            var r = Quantize(data.Rms, n, data.Max);
            var l = Quantize(data.BandLow, n, data.MaxLow);
            var m = Quantize(data.BandMid, n, data.MaxMid);
            var h = Quantize(data.BandHigh, n, data.MaxHigh);
            var tmp = file + ".tmp";
            using (var bw = new BinaryWriter(File.Create(tmp)))
            {
                bw.Write(Magic); bw.Write(Version); bw.Write(WaveformData.BinsPerSecond); bw.Write(n);
                bw.Write(p); bw.Write(r); bw.Write(l); bw.Write(m); bw.Write(h);
            }
            File.Move(tmp, file, true);
        }
        catch { }
    }

    static byte[] Quantize(float[] src, int n, float max)
    {
        float inv = 255f / Math.Max(max, 1e-4f);
        var b = new byte[n];
        for (int i = 0; i < n; i++) b[i] = (byte)Math.Min(255, MathF.Round(src[i] * inv));
        return b;
    }
}
