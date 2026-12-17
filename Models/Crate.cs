using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Claudio.Models;

/// <summary>A named list of tracks (by file path) taken from the library.</summary>
public sealed class Crate : INotifyPropertyChanged
{
    string name = "";
    int count;

    public string Name { get => name; set => Set(ref name, value); }
    public List<string> Paths { get; set; } = new();

    /// <summary>The "All tracks" entry at the top of the list (not saved).</summary>
    [JsonIgnore] public bool IsAll { get; init; }
    [JsonIgnore] public int Count { get => count; set => Set(ref count, value); }
    [JsonIgnore] public HashSet<string> Set_ { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Rebuild()
    {
        Set_.Clear();
        Paths = Paths.Where(p => Set_.Add(p)).ToList();
    }

    public bool Contains(string path) => Set_.Contains(path);

    public int Add(IEnumerable<string> paths)
    {
        int n = 0;
        foreach (var p in paths) if (Set_.Add(p)) { Paths.Add(p); n++; }
        return n;
    }

    public int Remove(IEnumerable<string> paths)
    {
        var gone = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        int before = Paths.Count;
        Paths.RemoveAll(gone.Contains);
        foreach (var p in gone) Set_.Remove(p);
        return before - Paths.Count;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Set<T>(ref T field, T value, [CallerMemberName] string? n = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
