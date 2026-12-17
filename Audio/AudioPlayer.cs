using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Claudio.Audio;

/// <summary>Plays one file at a time through WASAPI shared mode.</summary>
public sealed class AudioPlayer : IDisposable
{
    const int LatencyMs = 100;

    readonly object gate = new();
    WasapiOut? output;
    WaveStream? reader;
    VolumeSampleProvider? volumeProvider;
    bool stopRequested;
    float volume = 0.8f;

    /// <summary>Raised on the UI thread when a track plays to its end.</summary>
    public event Action? TrackEnded;
    public event Action<string>? Error;

    public bool IsOpen => reader != null;
    public bool IsPlaying => output?.PlaybackState == PlaybackState.Playing;
    public TimeSpan Duration => reader?.TotalTime ?? TimeSpan.Zero;

    public TimeSpan Position
    {
        get
        {
            var r = reader;
            if (r == null) return TimeSpan.Zero;
            var t = r.CurrentTime;
            // The reader runs ahead of the speakers by roughly the output buffer.
            if (IsPlaying) t -= TimeSpan.FromMilliseconds(LatencyMs);
            return t < TimeSpan.Zero ? TimeSpan.Zero : t;
        }
        set
        {
            var r = reader;
            if (r == null) return;
            if (value < TimeSpan.Zero) value = TimeSpan.Zero;
            if (value > r.TotalTime) value = r.TotalTime;
            lock (gate) r.CurrentTime = value;
        }
    }

    public float Volume
    {
        get => volume;
        set
        {
            volume = Math.Clamp(value, 0f, 1f);
            if (volumeProvider != null) volumeProvider.Volume = volume;
        }
    }

    public void Open(string path)
    {
        Close();
        var (stream, samples) = Task.Run(() => AudioReaderFactory.Open(path)).GetAwaiter().GetResult();
        try
        {
            volumeProvider = new VolumeSampleProvider(new LockedSampleProvider(samples, gate)) { Volume = volume };
            var o = new WasapiOut(AudioClientShareMode.Shared, true, LatencyMs);
            o.PlaybackStopped += OnPlaybackStopped;
            o.Init(volumeProvider);
            reader = stream;
            output = o;
        }
        catch
        {
            stream.Dispose();
            volumeProvider = null;
            throw;
        }
    }

    public void Play()
    {
        if (output == null) return;
        stopRequested = false;
        output.Play();
    }

    public void Pause() => output?.Pause();

    public void Stop()
    {
        if (output == null) return;
        if (output.PlaybackState != PlaybackState.Stopped)
        {
            stopRequested = true;
            output.Stop();
        }
        Position = TimeSpan.Zero;
    }

    public void Close()
    {
        var o = output;
        output = null;
        if (o != null)
        {
            o.PlaybackStopped -= OnPlaybackStopped;
            try { o.Stop(); } catch { }
            o.Dispose();
        }
        lock (gate)
        {
            reader?.Dispose();
            reader = null;
        }
        volumeProvider = null;
        stopRequested = false;
    }

    void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, output)) return;
        if (stopRequested) { stopRequested = false; return; }
        if (e.Exception != null) { Error?.Invoke("Playback stopped: " + e.Exception.Message); return; }
        TrackEnded?.Invoke();
    }

    public void Dispose() => Close();

    sealed class LockedSampleProvider(ISampleProvider source, object gate) : ISampleProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;
        public int Read(float[] buffer, int offset, int count)
        {
            lock (gate) return source.Read(buffer, offset, count);
        }
    }
}
