using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Claudio.Models;

public sealed class Track : INotifyPropertyChanged
{
    string path = "", artist = "", title = "", album = "", key = "", comment = "";
    double bpm;
    TimeSpan duration;
    DateTime dateAdded;
    bool favorite, tagsLoaded, missing, playing, keyMatch;
    double loudness;
    int bitrate, sampleRate;

    public string Path { get => path; set { if (Set(ref path, value)) { Changed(nameof(FileName)); Changed(nameof(FileType)); } } }
    public string Artist { get => artist; set { if (Set(ref artist, value)) Changed(nameof(DisplayName)); } }
    public string Title
    {
        get => title;
        set { if (Set(ref title, value)) { Changed(nameof(DisplayTitle)); Changed(nameof(DisplayName)); } }
    }
    public string Album { get => album; set => Set(ref album, value); }
    public string Key { get => key; set => Set(ref key, value); }
    public string Comment { get => comment; set => Set(ref comment, value); }
    public double Bpm { get => bpm; set { if (Set(ref bpm, value)) Changed(nameof(BpmText)); } }
    public TimeSpan Duration { get => duration; set { if (Set(ref duration, value)) Changed(nameof(DurationText)); } }
    public DateTime DateAdded { get => dateAdded; set { if (Set(ref dateAdded, value)) Changed(nameof(DateAddedText)); } }
    public bool IsFavorite { get => favorite; set => Set(ref favorite, value); }
    public int Bitrate { get => bitrate; set => Set(ref bitrate, value); }
    public int SampleRate { get => sampleRate; set => Set(ref sampleRate, value); }
    public bool TagsLoaded { get => tagsLoaded; set => tagsLoaded = value; }

    [JsonIgnore] public bool IsMissing { get => missing; set => Set(ref missing, value); }
    [JsonIgnore] public bool IsPlaying { get => playing; set => Set(ref playing, value); }
    /// <summary>Mixes in key with the playing track (highlighted green).</summary>
    [JsonIgnore] public bool IsKeyMatch { get => keyMatch; set => Set(ref keyMatch, value); }
    /// <summary>Measured loudness in dBFS (RMS of the loud parts); 0 = not measured yet.</summary>
    public double Loudness { get => loudness; set => Set(ref loudness, value); }

    [JsonIgnore] public string FileName => System.IO.Path.GetFileNameWithoutExtension(path);
    /// <summary>"MP3", "WAV", "FLAC" … from the file extension.</summary>
    [JsonIgnore] public string FileType => System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
    [JsonIgnore] public string DisplayTitle => title.Length > 0 ? title : FileName;
    [JsonIgnore] public string DisplayName => artist.Length > 0 ? $"{artist} - {DisplayTitle}" : DisplayTitle;
    [JsonIgnore] public string DurationText => duration <= TimeSpan.Zero ? "" : Fmt.Time(duration.TotalSeconds);
    [JsonIgnore] public string BpmText => bpm <= 0 ? "" : Math.Round(bpm).ToString("0", CultureInfo.InvariantCulture);
    [JsonIgnore] public string DateAddedText => dateAdded == default ? "" : dateAdded.ToString("yyyy-MM-dd HH:mm");

    /// <summary>Untagged files named "Artist - Title" still get sensible columns.</summary>
    public void ApplyFileNameFallback()
    {
        (artist, title) = NameFromFile();
    }

    /// <summary>"Artist - Title" from the file name (artist empty if there's no " - ").</summary>
    public (string Artist, string Title) NameFromFile()
    {
        var n = FileName;
        int i = n.IndexOf(" - ", StringComparison.Ordinal);
        return i > 0 ? (n[..i].Trim(), n[(i + 3)..].Trim()) : ("", n);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(name!);
        return true;
    }
}

/// <summary>ObservableCollection that can add or remove many items with a single refresh.</summary>
public sealed class TrackCollection : ObservableCollection<Track>
{
    public void AddRange(IEnumerable<Track> items)
    {
        CheckReentrancy();
        foreach (var t in items) Items.Add(t);
        Reset();
    }

    public void RemoveRange(ICollection<Track> items)
    {
        CheckReentrancy();
        var set = items as HashSet<Track> ?? new HashSet<Track>(items);
        for (int i = Items.Count - 1; i >= 0; i--)
            if (set.Contains(Items[i])) Items.RemoveAt(i);
        Reset();
    }

    void Reset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs("Count"));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

public static class Fmt
{
    public static string Time(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }
}
