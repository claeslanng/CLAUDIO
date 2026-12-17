using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using Claudio.Models;

namespace Claudio.Services;

public static class AppPaths
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CLAUDIO");
    public static string Settings => Path.Combine(Dir, "settings.json");
    public static string Playlist => Path.Combine(Dir, "playlist.json");
    public static string WaveformCache => Path.Combine(Dir, "waveforms");
    public static string ErrorLog => Path.Combine(Dir, "error.log");
}

public enum RepeatMode { Off, All, One }

public sealed class ColumnSetting
{
    public string Id { get; set; } = "";
    public bool Visible { get; set; }
    public double Width { get; set; }
}

public sealed class AppSettings
{
    public double JumpBackSeconds { get; set; } = 10;
    public double JumpForwardSeconds { get; set; } = 10;
    public bool FollowPlayhead { get; set; } = true;
    public bool ConfirmTrash { get; set; } = true;
    public double Volume { get; set; } = 80;
    public bool Muted { get; set; }
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; } = RepeatMode.All;
    public bool FavoritesOnly { get; set; }
    public bool AlwaysOnTop { get; set; }
    public string Theme { get; set; } = "Vinyl";
    public Claudio.Audio.WaveformStyle WaveformStyle { get; set; } = Claudio.Audio.WaveformStyle.Classic;

    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 900;
    public double WindowHeight { get; set; } = 760;
    public bool Maximized { get; set; }
    public double WaveformHeight { get; set; } = 200;

    public List<ColumnSetting>? Columns { get; set; }
    public string? SortColumn { get; set; }
    public bool SortDescending { get; set; }
    public string? LastTrackPath { get; set; }
    public double LastPosition { get; set; }

    public Dictionary<HotkeyAction, Hotkey> Hotkeys { get; set; } = DefaultHotkeys();

    public static Dictionary<HotkeyAction, Hotkey> DefaultHotkeys() => new()
    {
        [HotkeyAction.PlayPause] = new(ModifierKeys.None, Key.MediaPlayPause),
        [HotkeyAction.Stop] = new(ModifierKeys.None, Key.MediaStop),
        [HotkeyAction.Next] = new(ModifierKeys.None, Key.MediaNextTrack),
        [HotkeyAction.Previous] = new(ModifierKeys.None, Key.MediaPreviousTrack),
    };
}

public static class Store
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
    static readonly object PlaylistLock = new();

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings), Options) ?? new();
        }
        catch (Exception ex) { App.Log(ex); }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings s) => WriteAtomic(AppPaths.Settings, JsonSerializer.Serialize(s, Options));

    public static List<Track> LoadPlaylist()
    {
        try
        {
            if (File.Exists(AppPaths.Playlist))
                return JsonSerializer.Deserialize<List<Track>>(File.ReadAllText(AppPaths.Playlist), Options) ?? new();
        }
        catch (Exception ex) { App.Log(ex); }
        return new List<Track>();
    }

    public static void SavePlaylist(List<Track> tracks)
    {
        lock (PlaylistLock) WriteAtomic(AppPaths.Playlist, JsonSerializer.Serialize(tracks, Options));
    }

    static void WriteAtomic(string file, string text)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Dir);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, file, true);
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
