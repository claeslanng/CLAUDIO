using NAudio.Vorbis;
using NAudio.Wave;

namespace Claudio.Audio;

/// <summary>Opens the right decoder for a file. Call from an MTA thread (thread pool) so
/// Media Foundation readers can be used from the audio thread.</summary>
public static class AudioReaderFactory
{
    public static readonly string[] Extensions =
        { ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".wma", ".aif", ".aiff" };

    public static bool IsSupported(string path) =>
        Array.IndexOf(Extensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;

    public static (WaveStream Stream, ISampleProvider Samples) Open(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        WaveStream? stream = null;
        try
        {
            stream = ext switch
            {
                ".mp3" => new Mp3FileReader(path),
                ".wav" => new WaveFileReader(path),
                ".aif" or ".aiff" => new AiffFileReader(path),
                ".ogg" => new VorbisWaveReader(path),
                _ => new MediaFoundationReader(path),
            };
            return (stream, stream.ToSampleProvider());
        }
        catch when (ext is ".mp3" or ".wav" or ".aif" or ".aiff")
        {
            // Unusual encodings: let Media Foundation have a go.
            stream?.Dispose();
            var mf = new MediaFoundationReader(path);
            return (mf, mf.ToSampleProvider());
        }
    }
}
