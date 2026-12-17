using System.Collections;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Claudio.Audio;
using Claudio.Models;
using Claudio.Services;
using Microsoft.Win32;
using Track = Claudio.Models.Track;

namespace Claudio;

public partial class MainWindow : Window
{
    sealed record ColumnDef(string Id, string Header, string Menu, string? Path, double Width, bool DefaultVisible,
        TextAlignment Align, Comparison<Track> Compare);

    static readonly StringComparer Text = StringComparer.CurrentCultureIgnoreCase;

    static readonly ColumnDef[] Defs =
    {
        new("fav", "★", "Favorite (star)", null, 30, true, TextAlignment.Center, (a, b) => b.IsFavorite.CompareTo(a.IsFavorite)),
        new("artist", "Artist", "Artist", nameof(Track.Artist), 230, true, TextAlignment.Left,
            (a, b) => { int c = Text.Compare(a.Artist, b.Artist); return c != 0 ? c : Text.Compare(a.DisplayTitle, b.DisplayTitle); }),
        new("title", "Title", "Title", nameof(Track.DisplayTitle), 280, true, TextAlignment.Left, (a, b) => Text.Compare(a.DisplayTitle, b.DisplayTitle)),
        new("album", "Album", "Album", nameof(Track.Album), 170, false, TextAlignment.Left, (a, b) => Text.Compare(a.Album, b.Album)),
        new("time", "Time", "Time", nameof(Track.DurationText), 70, true, TextAlignment.Right, (a, b) => a.Duration.CompareTo(b.Duration)),
        new("key", "Key", "Key", nameof(Track.Key), 66, true, TextAlignment.Left, CompareKey),
        new("bpm", "BPM", "BPM", nameof(Track.BpmText), 68, true, TextAlignment.Right, (a, b) => a.Bpm.CompareTo(b.Bpm)),
        new("comment", "Comment", "Comment", nameof(Track.Comment), 180, false, TextAlignment.Left, (a, b) => Text.Compare(a.Comment, b.Comment)),
        new("added", "Date added", "Date added", nameof(Track.DateAddedText), 120, false, TextAlignment.Left, (a, b) => a.DateAdded.CompareTo(b.DateAdded)),
        new("file", "File name", "File name", nameof(Track.FileName), 260, false, TextAlignment.Left, (a, b) => Text.Compare(a.FileName, b.FileName)),
        new("type", "Type", "File type", nameof(Track.FileType), 64, true, TextAlignment.Left,
            (a, b) => { int c = Text.Compare(a.FileType, b.FileType); return c != 0 ? c : Text.Compare(a.DisplayName, b.DisplayName); }),
    };

    readonly TrackCollection tracks = new();
    readonly HashSet<string> trackPaths = new(StringComparer.OrdinalIgnoreCase);
    readonly ListCollectionView view;
    readonly AudioPlayer player = new();
    readonly WaveformService waves = new();
    readonly DispatcherTimer tickTimer, saveTimer, searchTimer, toastTimer;
    readonly Dictionary<string, GridViewColumn> columns = new();
    readonly Dictionary<GridViewColumn, ColumnDef> columnDefs = new();
    readonly List<Track> shuffleHistory = new();
    readonly Random rng = new();
    readonly AppSettings settings;
    HotkeyManager? hotkeys;
    Track? current;
    WaveformData? currentWave;
    BitmapSource? currentArt;
    readonly System.Collections.ObjectModel.ObservableCollection<Crate> crateItems = new();
    readonly Crate allCrate = new() { Name = "All tracks", IsAll = true };
    Crate? activeCrate;                       // null = all tracks
    List<Track>? dragTracks;                  // tracks being dragged out of the playlist
    readonly List<(string Text, Action Undo)> undoStack = new();
    MiniPlayerWindow? mini;
    CancellationTokenSource? loudnessCts;
    double trackGainDb;
    string? updateVersion;
    string[] searchTerms = Array.Empty<string>();

    public MainWindow()
    {
        InitializeComponent();
        settings = Store.LoadSettings();

        List.ItemsSource = tracks;
        view = (ListCollectionView)CollectionViewSource.GetDefaultView(tracks);
        view.Filter = FilterTrack;

        tickTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        tickTimer.Tick += (_, _) => Tick();
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); SavePlaylistAsync(); };
        searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); view.Refresh(); UpdateCount(); };
        toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };

        player.TrackEnded += OnTrackEnded;
        player.Error += msg => { ShowToast(msg); UpdatePlayState(); };
        Wave.SeekRequested += sec => { player.Position = TimeSpan.FromSeconds(sec); };

        BuildColumns();
        WatchColumnLayout();
        WatchColumnFit();
        List.ContextMenu = new ContextMenu();
        Wave.ContextMenu = new ContextMenu();
        Wave.ContextMenuOpening += Wave_ContextMenuOpening;
        List.ContextMenuOpening += List_ContextMenuOpening;
        List.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(OnHeaderClick));
        GridV.ColumnHeaderContextMenu = new ContextMenu();
        GridV.ColumnHeaderContextMenu.Opened += (_, _) =>
        {
            GridV.ColumnHeaderContextMenu.Items.Clear();
            foreach (var item in ColumnMenuItems()) GridV.ColumnHeaderContextMenu.Items.Add(item);
        };

        RestoreWindow();
        ApplySettingsToUi();

        var saved = Store.LoadPlaylist().Where(t => !string.IsNullOrEmpty(t.Path)).ToList();
        foreach (var t in saved) trackPaths.Add(t.Path);
        tracks.AddRange(saved.DistinctBy(t => t.Path, StringComparer.OrdinalIgnoreCase));
        LoadCrates();
        sortColumn = Defs.Any(d => d.Id == settings.SortColumn) ? settings.SortColumn : null;
        sortDesc = settings.SortDescending;
        ApplySort();
        UpdateCount();

        SourceInitialized += (_, _) =>
        {
            hotkeys = new HotkeyManager(this);
            hotkeys.Pressed += OnHotkey;
            ApplyHotkeys(quietly: true);
        };
        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += (_, _) => OnStateChanged();
        PreviewKeyDown += OnPreviewKeyDown;
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    void OnLoaded(object? sender, RoutedEventArgs e)
    {
        OnStateChanged();
        List.Focus();

        // Mark files that disappeared since last time.
        var snapshot = tracks.ToList();
        Task.Run(() => { foreach (var t in snapshot) t.IsMissing = !File.Exists(t.Path); });

        CheckForUpdate(manual: false);
        if (settings.MiniMode) Dispatcher.BeginInvoke(EnterMini, DispatcherPriority.ApplicationIdle);

        var args = Environment.GetCommandLineArgs().Skip(1).Where(a => File.Exists(a) || Directory.Exists(a)).ToArray();
        if (args.Length > 0) { AddPaths(args, playFirst: true, into: allCrate); return; }

        // Cue the last track (paused) where you left off.
        var last = tracks.FirstOrDefault(t => string.Equals(t.Path, settings.LastTrackPath, StringComparison.OrdinalIgnoreCase));
        if (last != null && File.Exists(last.Path))
        {
            List.SelectedItem = last;
            List.ScrollIntoView(last);
            PlayTrack(last, autoplay: false, startAt: settings.LastPosition);
        }
    }

    // ================================================================ other launches

    readonly List<string> pendingOpen = new();
    DispatcherTimer? openTimer;

    /// <summary>Called when CLAUDIO is launched again (e.g. a file opened from Explorer).</summary>
    public void OpenFromOtherInstance(string[] paths)
    {
        if (mini != null) { mini.Activate(); if (paths.Length == 0) return; }
        else
        {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        Topmost = true;  // nudge to the front past Windows' focus rules
        Topmost = settings.AlwaysOnTop;
        }

        if (paths.Length == 0) return;
        // Explorer starts one process per selected file: collect them briefly into one batch.
        pendingOpen.AddRange(paths);
        openTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        openTimer.Tick -= OpenTimer_Tick;
        openTimer.Tick += OpenTimer_Tick;
        openTimer.Stop();
        openTimer.Start();
    }

    void OpenTimer_Tick(object? sender, EventArgs e)
    {
        openTimer!.Stop();
        var batch = pendingOpen.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        pendingOpen.Clear();
        AddPaths(batch, playFirst: true, into: allCrate);
    }

    // ================================================================ playback

    void PlayTrack(Track t, bool scroll = false, bool autoplay = true, double startAt = 0)
    {
        if (!File.Exists(t.Path))
        {
            t.IsMissing = true;
            ShowToast("File not found: " + t.FileName);
            return;
        }
        waves.Cancel();
        if (!t.TagsLoaded) TagReader.Read(t);
        try
        {
            player.Open(t.Path);
        }
        catch (Exception ex)
        {
            if (current != null) current.IsPlaying = false;
            current = null;
            currentWave = null;
            SetArt(null);
            mini?.SetTrack(null, null, 0, null);
            UpdateKeyMatches();
            UpdateNowPlaying();
            Wave.SetTrack(null, 0);
            Wave.InfoText = "";
            SetTitle(null);
            ShowToast($"Couldn't play \"{t.FileName}\": {ex.Message}");
            UpdatePlayState();
            return;
        }

        if (current != null) current.IsPlaying = false;
        current = t;
        t.IsPlaying = true;
        t.IsMissing = false;

        double dur = player.Duration.TotalSeconds;
        if (t.Duration <= TimeSpan.Zero && dur > 0) t.Duration = player.Duration;
        if (startAt > 0 && startAt < dur - 1) player.Position = TimeSpan.FromSeconds(startAt);
        if (autoplay) player.Play();

        var data = waves.Begin(t.Path, dur, t.Bpm, () => Dispatcher.BeginInvoke(() =>
        {
            if (current != t) return;
            Wave.DataUpdated();
            mini?.DataUpdated();
        }));
        currentWave = data;
        Wave.SetTrack(data, dur);
        Wave.InfoText = BuildInfo(t);
        SetTitle(t);
        if (currentArt != null) SetArt(null);
        mini?.SetTrack(t, data, dur, null);
        LoadArt(t);
        ApplyTrackGain(t);
        UpdateKeyMatches();
        UpdateNowPlaying();
        settings.LastTrackPath = t.Path;
        if (scroll) List.ScrollIntoView(t);
        UpdatePlayState();
    }

    static string BuildInfo(Track t)
    {
        var parts = new List<string>();
        if (t.Bitrate > 0) parts.Add($"{t.Bitrate} kbps");
        if (t.SampleRate > 0) parts.Add($"{t.SampleRate / 1000.0:0.#} kHz");
        if (t.Bpm > 0) parts.Add($"{t.BpmText} BPM");
        if (t.Key.Length > 0) parts.Add(t.Key);
        return string.Join("   ·   ", parts);
    }

    void SetTitle(Track? t)
    {
        TitleText.Text = t == null ? "CLAUDIO" : t.DisplayName;
        Title = t == null ? "CLAUDIO" : $"{t.DisplayName} — CLAUDIO";
    }

    void PlayPause()
    {
        if (current == null || !player.IsOpen)
        {
            var t = List.SelectedItem as Track ?? view.Cast<Track>().FirstOrDefault(x => !x.IsMissing);
            if (t != null) PlayTrack(t);
            return;
        }
        if (player.IsPlaying) player.Pause();
        else player.Play();
        UpdatePlayState();
    }

    void StopPlayback()
    {
        player.Stop();
        UpdatePlayState();
    }

    List<Track> PlayOrder() => view.Cast<Track>().Where(t => !t.IsMissing || t == current).ToList();

    void PlayNext(bool auto)
    {
        var order = PlayOrder();
        if (order.Count == 0) { StopPlayback(); return; }
        Track next;
        if (settings.Shuffle && order.Count > 1)
        {
            do next = order[rng.Next(order.Count)]; while (next == current);
            if (current != null) shuffleHistory.Add(current);
            if (shuffleHistory.Count > 500) shuffleHistory.RemoveAt(0);
        }
        else
        {
            int i = current == null ? -1 : order.IndexOf(current);
            if (i + 1 < order.Count) next = order[i + 1];
            else if (!auto || settings.Repeat == RepeatMode.All) next = order[0];
            else { StopPlayback(); return; }
        }
        PlayTrack(next, scroll: true);
    }

    void PlayPrevious()
    {
        if (player.IsOpen && player.Position.TotalSeconds > 3)
        {
            player.Position = TimeSpan.Zero;
            Tick();
            return;
        }
        if (settings.Shuffle)
        {
            while (shuffleHistory.Count > 0)
            {
                var t = shuffleHistory[^1];
                shuffleHistory.RemoveAt(shuffleHistory.Count - 1);
                if (trackPaths.Contains(t.Path)) { PlayTrack(t, scroll: true); return; }
            }
        }
        var order = PlayOrder();
        if (order.Count == 0) return;
        int i = current == null ? 0 : order.IndexOf(current);
        PlayTrack(i > 0 ? order[i - 1] : (settings.Repeat == RepeatMode.All ? order[^1] : order[0]), scroll: true);
    }

    void OnTrackEnded()
    {
        if (settings.Repeat == RepeatMode.One && current != null)
        {
            player.Position = TimeSpan.Zero;
            player.Play();
            UpdatePlayState();
            return;
        }
        PlayNext(auto: true);
    }

    void Jump(double seconds)
    {
        if (!player.IsOpen) return;
        double dur = player.Duration.TotalSeconds;
        double p = Math.Clamp(player.Position.TotalSeconds + seconds, 0, Math.Max(0, dur - 0.25));
        player.Position = TimeSpan.FromSeconds(p);
        Tick();
    }

    void Tick()
    {
        double pos = current == null ? 0 : player.Position.TotalSeconds;
        Wave.SetPosition(pos);
        mini?.Tick(pos, player.IsOpen ? player.Duration.TotalSeconds : 0);
        UpdateNowTime();
    }

    void UpdatePlayState()
    {
        bool playing = player.IsPlaying;
        PlayIcon.Data = (Geometry)FindResource(playing ? "IconPause" : "IconPlay");
        PlayButton.SetResourceReference(ForegroundProperty, playing ? "AccentBrightBrush" : "TextBrush");
        if (playing && (WindowState != WindowState.Minimized || mini != null)) tickTimer.Start();
        else tickTimer.Stop();
        mini?.SetPlaying(playing);
        UpdateNowTime(force: true);
        Tick();
    }

    void SetVolume(double v)
    {
        ScheduleSettingsSave();
        settings.Volume = Math.Clamp(v, 0, 100);
        double x = settings.Volume / 100.0;
        double gain = Math.Pow(10, trackGainDb / 20);
        player.Volume = settings.Muted ? 0f : (float)(x * x * gain);
        MuteButton.Content = settings.Muted || settings.Volume == 0 ? "" : "";
        MuteButton.ToolTip = settings.Muted ? "Unmute" : $"Mute  (volume {settings.Volume:0}%)";
        VolumeSlider.ToolTip = $"Volume {settings.Volume:0}%  (scroll to change)";
    }

    // ================================================================ playlist

    sealed class TrackComparer(Comparison<Track> cmp, bool desc) : IComparer
    {
        public int Compare(object? x, object? y)
        {
            int c = cmp((Track)x!, (Track)y!);
            return desc ? -c : c;
        }
    }

    string? sortColumn;
    bool sortDesc;

    /// <summary>Sorts around the Camelot wheel (1A, 1B, 2A …) whatever notation the tag uses; unreadable keys last.</summary>
    static int CompareKey(Track a, Track b)
    {
        static int Rank(Track t) => Camelot.Parse(t.Key) is { } k ? k.Number * 2 + (k.Major ? 1 : 0) : int.MaxValue;
        int c = Rank(a).CompareTo(Rank(b));
        return c != 0 ? c : Text.Compare(a.Key, b.Key);
    }

    bool FilterTrack(object o)
    {
        var t = (Track)o;
        if (activeCrate != null && !activeCrate.Contains(t.Path)) return false;
        if (settings.FavoritesOnly && !t.IsFavorite) return false;
        foreach (var term in searchTerms)
        {
            if (!(Has(t.Artist, term) || Has(t.DisplayTitle, term) || Has(t.Album, term) || Has(t.Comment, term)
                  || Has(t.Key, term) || Has(t.FileName, term)))
                return false;
        }
        return true;

        static bool Has(string s, string term) => s.Contains(term, StringComparison.CurrentCultureIgnoreCase);
    }

    void BuildColumns()
    {
        var saved = settings.Columns ?? new List<ColumnSetting>();
        var ordered = new List<(ColumnDef def, ColumnSetting set)>();
        foreach (var s in saved)
        {
            var def = Defs.FirstOrDefault(d => d.Id == s.Id);
            if (def != null && ordered.All(o => o.def != def)) ordered.Add((def, s));
        }
        foreach (var d in Defs)
            if (ordered.All(o => o.def != d)) ordered.Add((d, new ColumnSetting { Id = d.Id, Visible = d.DefaultVisible, Width = d.Width }));

        foreach (var (def, set) in ordered)
        {
            var col = new GridViewColumn
            {
                Header = HeaderFor(def, null),
                // Saved widths are kept, but never narrower than the header (icon, name and sort arrow) needs.
                Width = Math.Max(set.Width >= 20 ? set.Width : def.Width, MinHeaderWidth(def)),
                CellTemplate = MakeTemplate(def),
            };
            columns[def.Id] = col;
            columnDefs[col] = def;
            if (set.Visible) GridV.Columns.Add(col);
        }
    }

    // Segoe MDL2 Assets glyphs for each column's header.
    static readonly Dictionary<string, string> HeaderIcons = new()
    {
        ["artist"] = "\uE77B",   // person
        ["title"] = "\uEC4F",    // music note
        ["album"] = "\uE93C",    // album
        ["time"] = "\uE121",     // clock
        ["key"] = "\uE192",      // key
        ["bpm"] = "\uE95E",      // heartbeat
        ["comment"] = "\uE90A",  // speech bubble
        ["added"] = "\uE787",    // calendar
        ["file"] = "\uE8A5",     // document
        ["type"] = "\uE8EC",     // tag
    };

    static double MinHeaderWidth(ColumnDef d) => d.Id switch { "time" => 70, "key" => 66, "bpm" => 68, "type" => 64, _ => 20 };

    // ================================================================ columns fill the window

    /// <summary>Text columns stretch with the window; the rest keep their width.</summary>
    static bool IsFlexible(string id) => id is "artist" or "title" or "album" or "comment" or "file";
    const double MinFlexWidth = 60;
    bool fitting;
    ScrollViewer? listScroller;

    /// <summary>Sizes the text columns so all visible columns exactly fill the list (no sideways scrolling).
    /// <paramref name="keep"/> is a column you just resized: it keeps its new width and the others make room.</summary>
    void FitColumns(GridViewColumn? keep = null)
    {
        if (fitting || !IsLoaded) return;
        listScroller ??= FindChild<ScrollViewer>(List);
        double avail = List.ActualWidth - 4;
        if (listScroller?.ComputedVerticalScrollBarVisibility == Visibility.Visible) avail -= SystemParameters.VerticalScrollBarWidth;
        if (avail < 100) return;

        static double W(GridViewColumn c) => double.IsNaN(c.Width) ? c.ActualWidth : c.Width;
        var visible = GridV.Columns.ToList();
        var flex = visible.Where(c => IsFlexible(columnDefs[c].Id)).ToList();
        double fixedSum = visible.Where(c => !flex.Contains(c)).Sum(W);
        if (flex.Count == 0) return;

        fitting = true;
        try
        {
            var others = flex.Where(c => c != keep).ToList();
            double room = avail - fixedSum;
            if (keep != null && flex.Contains(keep))
            {
                // The column you dragged keeps its width, as long as the others still get their minimum.
                double kw = Math.Clamp(W(keep), MinFlexWidth, Math.Max(MinFlexWidth, room - others.Count * MinFlexWidth));
                keep.Width = Math.Floor(kw);
                room -= keep.Width;
            }
            if (others.Count == 0) return;
            double sum = others.Sum(W);
            if (sum <= 0) sum = others.Count;
            double used = 0;
            for (int i = 0; i < others.Count; i++)
            {
                var c = others[i];
                double w = i == others.Count - 1 ? room - used : Math.Floor(Math.Max(MinFlexWidth, W(c) / sum * room));
                c.Width = Math.Max(MinFlexWidth, w);
                used += c.Width;
            }
        }
        finally { fitting = false; }
    }

    static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } r) return r;
        }
        return null;
    }

    void WatchColumnFit()
    {
        List.SizeChanged += (_, _) => FitColumns();
        GridV.Columns.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(() => FitColumns(), DispatcherPriority.Loaded);
        List.Loaded += (_, _) =>
        {
            listScroller = FindChild<ScrollViewer>(List);
            if (listScroller != null)
                listScroller.ScrollChanged += (_, e) => { if (e.ViewportWidthChange != 0) FitColumns(); };
            Dispatcher.BeginInvoke(() => FitColumns(), DispatcherPriority.Loaded);
        };
        // A column header's grip: the resized column keeps its width, the text columns make room.
        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Thumb { TemplatedParent: GridViewColumnHeader { Column: { } col } }) FitColumns(col);
            else FitColumns();
        }));
    }

    /// <summary>A column header: small icon, name, and the sort arrow when sorted by it.</summary>
    static object HeaderFor(ColumnDef d, string? sortArrow)
    {
        if (!HeaderIcons.TryGetValue(d.Id, out var glyph))
            return sortArrow == null ? d.Header : $"{d.Header} {sortArrow}";
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 5, 0), Opacity = 0.85,
        };
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = d.Header, VerticalAlignment = VerticalAlignment.Center });
        if (sortArrow != null)
            panel.Children.Add(new TextBlock { Text = sortArrow, FontSize = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 1, 0, 0) });
        return panel;
    }

    DataTemplate MakeTemplate(ColumnDef d)
    {
        if (d.Path == null) return (DataTemplate)FindResource("StarCell");
        if (d.Id == "key") return KeyCellTemplate();
        var f = new FrameworkElementFactory(typeof(TextBlock));
        f.SetBinding(TextBlock.TextProperty, new Binding(d.Path) { Mode = BindingMode.OneWay });
        f.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        f.SetValue(TextBlock.TextAlignmentProperty, d.Align);
        f.SetValue(TextBlock.MarginProperty, new Thickness(2, 0, 2, 0));
        return new DataTemplate { VisualTree = f };
    }

    IEnumerable<object> ColumnMenuItems()
    {
        foreach (var d in Defs)
        {
            var id = d.Id;
            yield return Item(d.Menu, () => ToggleColumn(id), check: GridV.Columns.Contains(columns[id]));
        }
    }

    /// <summary>Sort by any column (also hidden ones), the way a header click does.</summary>
    MenuItem SortMenu()
    {
        var m = new MenuItem { Header = "Sort by" };
        m.Items.Add(Item("Playlist order", () => SetSort(null, false), check: sortColumn == null));
        m.Items.Add(new Separator());
        foreach (var d in Defs)
        {
            var id = d.Id;
            m.Items.Add(Item(d.Menu, () => SetSort(id, sortColumn == id && !sortDesc), check: sortColumn == id));
        }
        m.Items.Add(new Separator());
        m.Items.Add(Item("Descending", () => SetSort(sortColumn, !sortDesc), check: sortDesc, enabled: sortColumn != null));
        return m;
    }

    void SetSort(string? id, bool desc)
    {
        sortColumn = id;
        sortDesc = id != null && desc;
        ApplySort();
    }

    void ToggleColumn(string id)
    {
        var col = columns[id];
        if (GridV.Columns.Contains(col))
        {
            if (GridV.Columns.Count > 1) GridV.Columns.Remove(col);
            return;
        }
        int defIndex = Array.FindIndex(Defs, d => d.Id == id);
        int insertAt = GridV.Columns.Count;
        for (int i = 0; i < GridV.Columns.Count; i++)
        {
            if (Array.IndexOf(Defs, columnDefs[GridV.Columns[i]]) > defIndex) { insertAt = i; break; }
        }
        GridV.Columns.Insert(insertAt, col);
    }

    void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader h || h.Column == null || h.Role == GridViewColumnHeaderRole.Padding) return;
        if (!columnDefs.TryGetValue(h.Column, out var def)) return;
        if (sortColumn != def.Id) { sortColumn = def.Id; sortDesc = false; }
        else if (!sortDesc) sortDesc = true;
        else { sortColumn = null; sortDesc = false; } // third click: back to playlist order
        ApplySort();
    }

    void ApplySort()
    {
        ScheduleSettingsSave();
        foreach (var (col, def) in columnDefs)
            col.Header = HeaderFor(def, def.Id == sortColumn ? (sortDesc ? "▼" : "▲") : null);
        var d = Defs.FirstOrDefault(x => x.Id == sortColumn);
        view.CustomSort = d == null ? null : new TrackComparer(d.Compare, sortDesc);
    }

    static string TotalTime(double secs) =>
        secs >= 3600 ? $"{(int)(secs / 3600)}h {(int)(secs % 3600 / 60)}m"
        : secs >= 60 ? $"{(int)(secs / 60)}m {(int)(secs % 60)}s"
        : $"{(int)secs}s";

    static string Size(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.0} MB"
        : $"{bytes / 1024.0:0} KB";

    DispatcherTimer? selectionTimer;

    void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Shift-selecting thousands of rows fires this a lot; summarise once things settle.
        selectionTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background,
            (_, _) => { selectionTimer!.Stop(); UpdateSelectionText(); }, Dispatcher);
        selectionTimer.Stop();
        selectionTimer.Start();
    }

    void UpdateSelectionText()
    {
        var sel = List.SelectedItems.Cast<Track>().ToList();
        if (sel.Count == 0) { SelectionText.Text = ""; return; }
        double secs = 0; long bytes = 0;
        foreach (var t in sel)
        {
            secs += t.Duration.TotalSeconds;
            try { var fi = new FileInfo(t.Path); if (fi.Exists) bytes += fi.Length; } catch { }
        }
        SelectionText.Text = sel.Count == 1
            ? $"1 track selected  ·  {TotalTime(secs)}  ·  {Size(bytes)}"
            : $"{sel.Count:N0} tracks selected  ·  {TotalTime(secs)}  ·  {Size(bytes)}";
    }

    void UpdateCount()
    {
        int shown = 0;
        double secs = 0;
        foreach (Track t in view) { shown++; secs += t.Duration.TotalSeconds; }
        string dur = TotalTime(secs);
        int total = activeCrate == null ? tracks.Count : activeCrate.Paths.Count(trackPaths.Contains);
        string where = activeCrate == null ? "" : activeCrate.Name + "  ·  ";
        CountText.Text = shown == total
            ? $"{where}{total:N0} tracks  ·  {dur}"
            : $"{where}{shown:N0} of {total:N0} tracks  ·  {dur}";
        bool emptyCrate = activeCrate != null && total == 0 && tracks.Count > 0;
        EmptyHint.Visibility = tracks.Count == 0 || emptyCrate ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = emptyCrate ? $"{activeCrate!.Name} is empty" : "Drop music files or folders here";
        EmptySub.Text = emptyCrate
            ? "Drag tracks from All tracks onto it, or right-click tracks  →  Add to crate"
            : "or use the menu  ☰  →  Add files / Add folder";
        UpdateCrateCounts();
    }

    async void AddPaths(string[] paths, bool playFirst = false, Crate? into = null)
    {
        into ??= activeCrate;
        var files = await Task.Run(() => ExpandPaths(paths));
        var added = new List<Track>();
        var now = DateTime.Now;
        foreach (var f in files)
        {
            if (!trackPaths.Add(f)) continue;
            var t = new Track { Path = f, DateAdded = now };
            t.ApplyFileNameFallback();
            added.Add(t);
        }
        if (added.Count > 0) tracks.AddRange(added);
        int intoCrate = 0;
        if (into != null && !into.IsAll && files.Count > 0)
        {
            intoCrate = into.Add(files);
            if (intoCrate > 0) { SaveCrates(); view.Refresh(); }
        }
        UpdateCount();

        if (playFirst && files.Count > 0)
        {
            var first = tracks.FirstOrDefault(t => string.Equals(t.Path, files[0], StringComparison.OrdinalIgnoreCase));
            if (first != null) { List.SelectedItem = first; PlayTrack(first, scroll: true); }
        }
        if (added.Count == 0)
        {
            if (files.Count == 0) ShowToast("No supported audio files found");
            else if (intoCrate > 0) ShowToast($"Added {intoCrate:N0} to {into!.Name}");
            return;
        }
        ShowToast((added.Count == 1 ? $"Added {added[0].FileName}" : $"Added {added.Count:N0} tracks") + (into != null && !into.IsAll ? $" to {into.Name}" : ""));
        await Task.Run(() => TagReader.ReadAll(added));
        if (sortColumn != null) view.Refresh();
        UpdateKeyMatches();
        if (current != null && added.Contains(current)) Wave.InfoText = BuildInfo(current);
        UpdateCount();
        ScheduleSave();
    }

    static List<string> ExpandPaths(IEnumerable<string> paths)
    {
        var result = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p))
                {
                    var files = Directory.EnumerateFiles(p, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                        .Where(AudioReaderFactory.IsSupported)
                        .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);
                    result.AddRange(files);
                }
                else if (File.Exists(p) && AudioReaderFactory.IsSupported(p))
                {
                    result.Add(Path.GetFullPath(p));
                }
            }
            catch (Exception ex) { App.Log(ex); }
        }
        return result;
    }

    List<Track> Selected() => List.SelectedItems.Cast<Track>().ToList();

    /// <summary>Removes tracks from the library (and every crate). Files stay on disk.</summary>
    void RemoveTracks(ICollection<Track> items, string? undoText = null)
    {
        if (items.Count == 0) return;
        int index = List.SelectedIndex;
        if (undoText != null)
        {
            var set = new HashSet<Track>(items);
            var positions = tracks.Select((t, i) => (t, i)).Where(x => set.Contains(x.t)).ToList();
            var inCrates = crateItems.Where(c => !c.IsAll)
                .Select(c => (c, paths: c.Paths.Where(p => set.Any(t => string.Equals(t.Path, p, StringComparison.OrdinalIgnoreCase))).ToList()))
                .Where(x => x.paths.Count > 0).ToList();
            PushUndo(undoText, () =>
            {
                foreach (var (t, i) in positions)
                {
                    if (!trackPaths.Add(t.Path)) continue;
                    tracks.Insert(Math.Min(i, tracks.Count), t);
                }
                foreach (var (c, paths) in inCrates) c.Add(paths);
                SaveCrates();
                view.Refresh();
                UpdateCount();
                ScheduleSave();
            });
        }
        foreach (var t in items) trackPaths.Remove(t.Path);
        tracks.RemoveRange(items);
        var gonePaths = items.Select(t => t.Path).ToList();
        bool crateChanged = false;
        foreach (var c in crateItems) if (!c.IsAll && c.Remove(gonePaths) > 0) crateChanged = true;
        if (crateChanged) SaveCrates();
        if (view.Count > 0)
        {
            List.SelectedIndex = Math.Clamp(index, 0, view.Count - 1);
            if (List.ItemContainerGenerator.ContainerFromIndex(List.SelectedIndex) is ListViewItem li) li.Focus();
            else List.Focus();
        }
        UpdateCount();
        ScheduleSave();
    }

    void RemoveSelected()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        if (activeCrate != null) { RemoveFromCrate(activeCrate, sel); return; }
        RemoveTracks(sel, sel.Count == 1 ? $"Removed {sel[0].DisplayName}" : $"Removed {sel.Count:N0} tracks");
        ShowUndoToast();
    }

    void RemoveFromCrate(Crate c, List<Track> sel)
    {
        int index = List.SelectedIndex;
        var paths = sel.Select(t => t.Path).ToList();
        if (c.Remove(paths) == 0) return;
        PushUndo(sel.Count == 1 ? $"Removed {sel[0].DisplayName} from {c.Name}" : $"Removed {sel.Count:N0} tracks from {c.Name}",
            () => { c.Add(paths); SaveCrates(); view.Refresh(); UpdateCount(); });
        SaveCrates();
        view.Refresh();
        if (view.Count > 0) List.SelectedIndex = Math.Clamp(index, 0, view.Count - 1);
        UpdateCount();
        ShowUndoToast();
    }

    void PushUndo(string text, Action undo)
    {
        undoStack.Add((text, undo));
        if (undoStack.Count > 30) undoStack.RemoveAt(0);
    }

    void ShowUndoToast() { if (undoStack.Count > 0) ShowToast(undoStack[^1].Text + "   ·   Ctrl+Z to undo"); }

    void Undo()
    {
        if (undoStack.Count == 0) { ShowToast("Nothing to undo"); return; }
        var (text, undo) = undoStack[^1];
        undoStack.RemoveAt(undoStack.Count - 1);
        undo();
        ShowToast("Undone: " + text);
    }

    void TrashSelected()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        string msg = sel.Count == 1
            ? $"Move \"{sel[0].FileName}\" to the Recycle Bin?\n\nThe file is removed from your disk and the playlist. You can restore it from the Recycle Bin."
            : $"Move {sel.Count} files to the Recycle Bin?\n\nThey're removed from your disk and the playlist. You can restore them from the Recycle Bin.";
        if (settings.ConfirmTrash && !DarkDialog.Confirm(this, "Move to Recycle Bin", msg, "Move to Recycle Bin")) return;

        bool hitCurrent = current != null && sel.Contains(current);
        bool wasPlaying = hitCurrent && player.IsPlaying;
        Track? nextAfter = null;
        if (hitCurrent)
        {
            var order = PlayOrder();
            int i = order.IndexOf(current!);
            nextAfter = order.Skip(i + 1).Concat(order.Take(Math.Max(0, i))).FirstOrDefault(t => !sel.Contains(t));
            waves.CancelAndWait();
            player.Close();
            current!.IsPlaying = false;
            current = null;
            currentWave = null;
            Wave.SetTrack(null, 0);
            Wave.InfoText = "";
            SetTitle(null);
            SetArt(null);
            mini?.SetTrack(null, null, 0, null);
            UpdateKeyMatches();
            UpdateNowPlaying();
        }

        var existing = sel.Where(t => File.Exists(t.Path)).Select(t => t.Path).ToList();
        if (!RecycleBin.Send(existing, new WindowInteropHelper(this).Handle, out var error))
            ShowToast("Couldn't move to the Recycle Bin: " + error);

        var gone = sel.Where(t => !File.Exists(t.Path)).ToList();
        RemoveTracks(gone);
        if (gone.Count > 0 && error == null)
            ShowToast(gone.Count == 1 ? $"Moved {gone[0].FileName} to the Recycle Bin" : $"Moved {gone.Count} files to the Recycle Bin");
        if (wasPlaying && nextAfter != null) PlayTrack(nextAfter, scroll: true);
        UpdatePlayState();
    }

    void EditInfo(List<Track> sel)
    {
        sel = sel.Where(t => File.Exists(t.Path)).ToList();
        if (sel.Count == 0) { ShowToast("These files can't be found"); return; }
        var dlg = new TagEditorWindow(sel.Select(t => t.Path).ToList()) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Changes.Count == 0) return;

        // The playing file is held open: release it while writing, then carry on where it was.
        var playing = current != null && sel.Contains(current) ? current : null;
        double pos = 0;
        bool wasPlaying = false;
        if (playing != null)
        {
            pos = player.Position.TotalSeconds;
            wasPlaying = player.IsPlaying;
            waves.CancelAndWait();
            player.Close();
        }

        var errors = TagReader.Write(sel.Select(t => t.Path), dlg.Changes);
        foreach (var t in sel) TagReader.Read(t);
        if (playing != null) PlayTrack(playing, autoplay: wasPlaying, startAt: pos);

        if (sortColumn != null) view.Refresh();
        UpdateKeyMatches();
        UpdateNowPlaying();
        mini?.SetInfo(current);
        ScheduleSave();
        ShowToast(errors.Count == 0
            ? (sel.Count == 1 ? $"Saved info for {sel[0].DisplayName}" : $"Saved info for {sel.Count} files")
            : "Couldn't save: " + string.Join("; ", errors.Take(3)));
    }

    void ToggleFavorite(IList<Track> items)
    {
        if (items.Count == 0) return;
        bool value = items.Any(t => !t.IsFavorite);
        foreach (var t in items) t.IsFavorite = value;
        ScheduleSave();
    }

    void RemoveMissing()
    {
        foreach (var t in tracks) t.IsMissing = !File.Exists(t.Path);
        var missing = tracks.Where(t => t.IsMissing && t != current).ToList();
        RemoveTracks(missing, $"Removed {missing.Count} missing files");
        if (missing.Count == 0) ShowToast("No missing files"); else ShowUndoToast();
    }

    void ClearPlaylist()
    {
        if (tracks.Count == 0) return;
        if (!DarkDialog.Confirm(this, "Clear playlist", $"Remove all {tracks.Count:N0} tracks from CLAUDIO, and from your crates?\n\nYour files stay on disk. Ctrl+Z brings them back.", "Clear playlist")) return;
        waves.Cancel();
        player.Close();
        if (current != null) current.IsPlaying = false;
        current = null;
        currentWave = null;
        Wave.SetTrack(null, 0);
        Wave.InfoText = "";
        SetTitle(null);
        SetArt(null);
        mini?.SetTrack(null, null, 0, null);
        RemoveTracks(tracks.ToList(), "Cleared the playlist");
        shuffleHistory.Clear();
        UpdateKeyMatches();
        UpdateNowPlaying();
        UpdatePlayState();
        ShowUndoToast();
    }

    async void RefreshTags()
    {
        var all = tracks.ToList();
        ShowToast($"Re-reading tags for {all.Count:N0} tracks…");
        await Task.Run(() => TagReader.ReadAll(all));
        if (sortColumn != null) view.Refresh();
        UpdateKeyMatches();
        UpdateNowPlaying();
        if (current != null) Wave.InfoText = BuildInfo(current);
        UpdateCount();
        ScheduleSave();
        ShowToast("Tags refreshed");
    }

    void AddFilesDialog()
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Add music files",
            Filter = "Audio files|" + string.Join(";", AudioReaderFactory.Extensions.Select(e => "*" + e)) + "|All files|*.*",
        };
        if (dlg.ShowDialog(this) == true) AddPaths(dlg.FileNames);
    }

    void AddFolderDialog()
    {
        var dlg = new OpenFolderDialog { Title = "Add a music folder", Multiselect = true };
        if (dlg.ShowDialog(this) == true) AddPaths(dlg.FolderNames);
    }

    void ShowInExplorer(Track t)
    {
        try { Process.Start("explorer.exe", $"/select,\"{t.Path}\""); }
        catch (Exception ex) { ShowToast("Couldn't open Explorer: " + ex.Message); }
    }

    // ================================================================ menus

    static MenuItem Item(string header, Action click, string? gesture = null, bool? check = null, bool enabled = true)
    {
        var m = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        if (check.HasValue) m.IsChecked = check.Value;
        m.Click += (_, _) => click();
        return m;
    }

    void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        var m = new ContextMenu { PlacementTarget = MenuButton, Placement = PlacementMode.Bottom };
        if (updateVersion != null)
        {
            m.Items.Add(Item($"Download CLAUDIO {updateVersion}…", OpenDownloadPage));
            m.Items.Add(new Separator());
        }
        m.Items.Add(Item("Add files…", AddFilesDialog, "Ctrl+O"));
        m.Items.Add(Item("Add folder…", AddFolderDialog, "Ctrl+Shift+O"));
        m.Items.Add(Item("New crate…", () => { var c = NewCrate(); if (c != null) CrateList.SelectedItem = c; }, "Ctrl+N"));
        m.Items.Add(Item("Undo", Undo, "Ctrl+Z", enabled: undoStack.Count > 0));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Mini player", EnterMini, "Ctrl+M"));
        m.Items.Add(Item("Show crates", ToggleCrates, check: settings.ShowCrates));
        var cols = new MenuItem { Header = "Columns" };
        foreach (var i in ColumnMenuItems()) cols.Items.Add(i);
        m.Items.Add(cols);
        m.Items.Add(SortMenu());
        m.Items.Add(Item("Show favorites only", ToggleFavFilter, check: settings.FavoritesOnly));
        m.Items.Add(Item("Always on top", ToggleAlwaysOnTop, "Ctrl+T", check: settings.AlwaysOnTop));
        m.Items.Add(StyleMenu());
        var themes = new MenuItem { Header = "Theme" };
        foreach (var t in Theme.All)
        {
            var theme = t;
            themes.Items.Add(Item(t.Name, () => SetTheme(theme), check: Theme.Find(settings.Theme).Name == t.Name));
        }
        m.Items.Add(themes);
        m.Items.Add(Item("Follow playhead when zoomed", () => SetFollow(!settings.FollowPlayhead), "L", check: settings.FollowPlayhead));
        m.Items.Add(PhraseMenu());
        m.Items.Add(Item("Highlight key matches in green", ToggleKeyMatches, check: settings.HighlightKeyMatches));
        m.Items.Add(Item("Even out volume between tracks", ToggleEvenVolume, check: settings.EvenVolume));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Refresh tags", RefreshTags, enabled: tracks.Count > 0));
        m.Items.Add(Item("Find duplicates", FindDuplicates, enabled: tracks.Count > 0));
        m.Items.Add(Item("Find missing files…", LocateMissing, enabled: tracks.Count > 0));
        m.Items.Add(Item("Remove missing files", RemoveMissing, enabled: tracks.Count > 0));
        m.Items.Add(Item("Clear playlist", ClearPlaylist, enabled: tracks.Count > 0));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Settings…", OpenSettings));
        m.Items.Add(Item("Check for updates", () => CheckForUpdate(manual: true)));
        m.Items.Add(Item("Exit", Close, "Alt+F4"));
        m.IsOpen = true;
    }

    void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (FindAncestor<GridViewColumnHeader>(e.OriginalSource as DependencyObject) != null) return;
        var sel = Selected();
        if (sel.Count == 0) { e.Handled = true; return; }
        var m = List.ContextMenu!;
        m.Items.Clear();
        m.Items.Add(Item("Play", () => PlayTrack(sel[0]), "Enter"));
        m.Items.Add(Item(sel.All(t => t.IsFavorite) ? "Remove star" : "Star", () => ToggleFavorite(sel), "F"));
        m.Items.Add(Item(sel.Count == 1 ? "Edit info…" : $"Edit info of {sel.Count} files…", () => EditInfo(sel), "Ctrl+I"));
        m.Items.Add(new Separator());
        m.Items.Add(AddToCrateMenu(sel));
        if (activeCrate != null)
            m.Items.Add(Item(sel.Count == 1 ? $"Remove from {activeCrate.Name}" : $"Remove {sel.Count} from {activeCrate.Name}", RemoveSelected, "Del"));
        m.Items.Add(Item(activeCrate != null ? (sel.Count == 1 ? "Remove from CLAUDIO" : $"Remove {sel.Count} from CLAUDIO") : (sel.Count == 1 ? "Remove from playlist" : $"Remove {sel.Count} from playlist"),
            () => { RemoveTracks(sel, sel.Count == 1 ? $"Removed {sel[0].DisplayName}" : $"Removed {sel.Count:N0} tracks"); ShowUndoToast(); }, activeCrate != null ? "" : "Del"));
        m.Items.Add(Item(sel.Count == 1 ? "Move file to Recycle Bin" : $"Move {sel.Count} files to Recycle Bin", TrashSelected, "Shift+Del"));
        m.Items.Add(new Separator());
        m.Items.Add(Item("Show in Explorer", () => ShowInExplorer(sel[0]), enabled: sel.Count == 1));
    }

    // ================================================================ settings / hotkeys

    void ApplySettingsToUi()
    {
        UpdateJumpTips();
        ApplyCratesVisibility();
        Wave.FollowPlayhead = settings.FollowPlayhead;
        FollowButton.IsChecked = settings.FollowPlayhead;
        UpdateFollowTip();
        Wave.WaveStyle = settings.WaveformStyle;
        StyleName.Text = StyleLabel(settings.WaveformStyle);
        var theme = Theme.Find(settings.Theme);
        Wave.Palette = theme.Wave;
        ThemeName.Text = theme.Name;
        ApplyIcon(theme);
        ShuffleButton.IsChecked = settings.Shuffle;
        UpdateShuffleTip();
        FavFilterButton.IsChecked = settings.FavoritesOnly;
        UpdateRepeatButton();
        UpdateAlwaysOnTop();
        VolumeSlider.Value = settings.Volume;
        SetVolume(settings.Volume);
    }

    void UpdateRepeatButton()
    {
        RepeatButton.Content = settings.Repeat == RepeatMode.One ? "" : "";
        RepeatButton.SetResourceReference(ForegroundProperty, settings.Repeat == RepeatMode.Off ? "DimBrush" : "AccentBrightBrush");
        RepeatButton.ToolTip = settings.Repeat switch
        {
            RepeatMode.Off => "Repeat: off",
            RepeatMode.All => "Repeat: playlist",
            _ => "Repeat: this track",
        };
    }

    IEnumerable<MenuItem> StyleItems()
    {
        foreach (var (s, name) in new[]
        {
            (WaveformStyle.Classic, "Classic"), (WaveformStyle.Scope, "Scope"),
            (WaveformStyle.Spectrum, "Spectrum (3-band)"), (WaveformStyle.Rgb, "RGB (bass red, mids green, highs blue)"),
            (WaveformStyle.Bars, "Bars"),
        })
        {
            var style = s;
            yield return Item(name, () => SetWaveformStyle(style), check: settings.WaveformStyle == style);
        }
    }

    MenuItem StyleMenu()
    {
        var m = new MenuItem { Header = "Waveform style" };
        foreach (var i in StyleItems()) m.Items.Add(i);
        return m;
    }

    void SetWaveformStyle(WaveformStyle s)
    {
        ScheduleSettingsSave();
        settings.WaveformStyle = s;
        Wave.WaveStyle = s;
        mini?.ApplyTheme(Theme.Find(settings.Theme), s);
        StyleName.Text = StyleLabel(s);
    }

    static string StyleLabel(WaveformStyle s) => s == WaveformStyle.Rgb ? "RGB" : s.ToString();

    void CycleStyle(int step)
    {
        var all = Enum.GetValues<WaveformStyle>();
        int i = Array.IndexOf(all, settings.WaveformStyle);
        SetWaveformStyle(all[((i + step) % all.Length + all.Length) % all.Length]);
    }

    void CycleTheme(int step)
    {
        int i = Array.FindIndex(Theme.All, t => t.Name == Theme.Find(settings.Theme).Name);
        SetTheme(Theme.All[((i + step) % Theme.All.Length + Theme.All.Length) % Theme.All.Length]);
    }

    void SetTheme(Theme theme)
    {
        ScheduleSettingsSave();
        settings.Theme = theme.Name;
        theme.Apply();
        Wave.Palette = theme.Wave;
        ThemeName.Text = theme.Name;
        ApplyIcon(theme);
        mini?.ApplyTheme(theme, settings.WaveformStyle);
    }

    /// <summary>The taskbar and title-bar icon take the theme's colours.</summary>
    void ApplyIcon(Theme theme)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/Assets/Icons/{theme.Name}.ico");
            var decoder = BitmapDecoder.Create(uri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            // Window.Icon: WPF picks the small and large sizes from the .ico's frames.
            Icon = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            int want = (int)Math.Ceiling(TitleIcon.Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
            TitleIcon.Source = decoder.Frames.Where(f => f.PixelWidth >= want).OrderBy(f => f.PixelWidth).FirstOrDefault()
                ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    void SetFollow(bool on)
    {
        ScheduleSettingsSave();
        settings.FollowPlayhead = on;
        Wave.FollowPlayhead = on;
        FollowButton.IsChecked = on;
        UpdateFollowTip();
    }

    void UpdateFollowTip() => FollowButton.ToolTip = settings.FollowPlayhead
        ? "Follow is on: the zoomed waveform keeps the playhead in view.\nIt pauses by itself when you zoom or scroll elsewhere,\nand picks up again when the playhead reaches your view or you click to seek.  (L)"
        : "Follow is off: the zoomed waveform stays where you put it.  (L)";

    void StylePrev_Click(object s, RoutedEventArgs e) => CycleStyle(-1);
    void StyleNext_Click(object s, RoutedEventArgs e) => CycleStyle(1);
    void StyleName_Click(object s, MouseButtonEventArgs e) => CycleStyle(1);
    void StyleName_Wheel(object s, MouseWheelEventArgs e) { CycleStyle(e.Delta > 0 ? -1 : 1); e.Handled = true; }
    void ThemePrev_Click(object s, RoutedEventArgs e) => CycleTheme(-1);
    void ThemeNext_Click(object s, RoutedEventArgs e) => CycleTheme(1);
    void ThemeName_Click(object s, MouseButtonEventArgs e) => CycleTheme(1);
    void ThemeName_Wheel(object s, MouseWheelEventArgs e) { CycleTheme(e.Delta > 0 ? -1 : 1); e.Handled = true; }
    void Follow_Click(object s, RoutedEventArgs e) => SetFollow(FollowButton.IsChecked == true);

    void Wave_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var m = Wave.ContextMenu!;
        m.Items.Clear();
        foreach (var i in StyleItems()) m.Items.Add(i);
        m.Items.Add(new Separator());
        m.Items.Add(Item("Follow playhead", () => SetFollow(!settings.FollowPlayhead), "L", check: settings.FollowPlayhead));
        m.Items.Add(Item("Reset zoom", Wave.ResetZoom, "Esc / double-click"));
        m.Items.Add(new Separator());
        m.Items.Add(Item($"Back {settings.PhraseBars} bars", () => JumpPhrase(-1), "Shift+Left"));
        m.Items.Add(Item($"Forward {settings.PhraseBars} bars", () => JumpPhrase(1), "Shift+Right"));
        m.Items.Add(Item("Next drop", JumpToNextDrop, "D"));
        m.Items.Add(PhraseMenu());
    }

    void ToggleAlwaysOnTop()
    {
        ScheduleSettingsSave();
        settings.AlwaysOnTop = !settings.AlwaysOnTop;
        UpdateAlwaysOnTop();
        ShowToast(settings.AlwaysOnTop ? "Always on top: on" : "Always on top: off");
    }

    void UpdateAlwaysOnTop()
    {
        Topmost = settings.AlwaysOnTop;
        PinButton.Content = settings.AlwaysOnTop ? "" : ""; // pinned / pin
        PinButton.SetResourceReference(ForegroundProperty, settings.AlwaysOnTop ? "AccentBrightBrush" : "ChromeTextBrush");
        PinButton.ToolTip = settings.AlwaysOnTop ? "Always on top: on  (Ctrl+T)" : "Always on top: off  (Ctrl+T)";
    }

    void ApplyHotkeys(bool quietly = false)
    {
        if (hotkeys == null) return;
        var failed = hotkeys.Apply(settings.Hotkeys);
        if (failed.Count > 0 && !quietly)
            ShowToast("Another app is already using: " + string.Join(", ", failed));
        else if (failed.Count > 0)
            App.Log(new InvalidOperationException("Hotkeys not registered: " + string.Join(", ", failed)));
    }

    void OpenSettings()
    {
        hotkeys?.Clear(); // let the settings window see the keys you press
        var dlg = new SettingsWindow(settings) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            ApplySettingsToUi();
            Store.SaveSettings(settings);
        }
        ApplyHotkeys();
    }

    void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.PlayPause: PlayPause(); break;
            case HotkeyAction.Stop: StopPlayback(); break;
            case HotkeyAction.Next: PlayNext(false); break;
            case HotkeyAction.Previous: PlayPrevious(); break;
            case HotkeyAction.JumpBack: Jump(-settings.JumpBackSeconds); break;
            case HotkeyAction.JumpForward: Jump(settings.JumpForwardSeconds); break;
            case HotkeyAction.ToggleFavorite:
                if (current != null)
                {
                    ToggleFavorite(new[] { current });
                    ShowToast(current.IsFavorite ? $"★ Starred {current.DisplayName}" : $"Removed star from {current.DisplayName}");
                }
                break;
            case HotkeyAction.VolumeUp: VolumeSlider.Value = Math.Min(100, VolumeSlider.Value + 5); break;
            case HotkeyAction.VolumeDown: VolumeSlider.Value = Math.Max(0, VolumeSlider.Value - 5); break;
        }
    }

    void ToggleFavFilter()
    {
        ScheduleSettingsSave();
        settings.FavoritesOnly = !settings.FavoritesOnly;
        FavFilterButton.IsChecked = settings.FavoritesOnly;
        view.Refresh();
        UpdateCount();
    }

    // ================================================================ input

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;

        if (key == Key.F && mods == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; return; }
        if (key == Key.O && mods == ModifierKeys.Control) { AddFilesDialog(); e.Handled = true; return; }
        if (key == Key.T && mods == ModifierKeys.Control) { ToggleAlwaysOnTop(); e.Handled = true; return; }
        if (key == Key.I && mods == ModifierKeys.Control && Selected().Count > 0) { EditInfo(Selected()); e.Handled = true; return; }
        if (key == Key.O && mods == (ModifierKeys.Control | ModifierKeys.Shift)) { AddFolderDialog(); e.Handled = true; return; }
        if (key == Key.M && mods == ModifierKeys.Control) { ToggleMini(); e.Handled = true; return; }
        if (key == Key.N && mods == ModifierKeys.Control) { var c = NewCrate(); if (c != null) CrateList.SelectedItem = c; e.Handled = true; return; }
        if (key == Key.Z && mods == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox) { Undo(); e.Handled = true; return; }

        if (Keyboard.FocusedElement is TextBox)
        {
            if (key == Key.Escape) { SearchBox.Clear(); List.Focus(); e.Handled = true; }
            else if (key is Key.Down or Key.Enter && view.Count > 0)
            {
                if (List.SelectedIndex < 0) List.SelectedIndex = 0;
                if (List.ItemContainerGenerator.ContainerFromIndex(List.SelectedIndex) is ListViewItem li) li.Focus(); else List.Focus();
                e.Handled = true;
            }
            return;
        }

        bool handled = true;
        switch (key)
        {
            case Key.Space when mods == ModifierKeys.None: PlayPause(); break;
            case Key.Left when mods == ModifierKeys.None: Jump(-settings.JumpBackSeconds); break;
            case Key.Right when mods == ModifierKeys.None: Jump(settings.JumpForwardSeconds); break;
            case Key.Left when mods == ModifierKeys.Control: PlayPrevious(); break;
            case Key.Left when mods == ModifierKeys.Shift: JumpPhrase(-1); break;
            case Key.Right when mods == ModifierKeys.Shift: JumpPhrase(1); break;
            case Key.D when mods == ModifierKeys.None: JumpToNextDrop(); break;
            case Key.Right when mods == ModifierKeys.Control: PlayNext(false); break;
            case Key.Delete when mods == ModifierKeys.None: RemoveSelected(); break;
            case Key.Delete when mods == ModifierKeys.Shift: TrashSelected(); break;
            case Key.F when mods == ModifierKeys.None:
                var sel = Selected();
                ToggleFavorite(sel.Count > 0 ? sel : current != null ? new List<Track> { current } : sel);
                break;
            case Key.Enter when mods == ModifierKeys.None:
                if (List.SelectedItem is Track t) PlayTrack(t); else handled = false;
                break;
            case Key.Escape when mods == ModifierKeys.None: Wave.ResetZoom(); break;
            case Key.L when mods == ModifierKeys.None: SetFollow(!settings.FollowPlayhead); break;
            default: handled = false; break;
        }
        e.Handled = handled;
    }

    void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject)?.DataContext is Track t) PlayTrack(t);
    }

    // Drag-out state: tracks can be dragged from the playlist to Explorer, Rekordbox, etc.
    Point dragStart;
    ListViewItem? dragItem;
    bool dragKeepSelection, draggingOut;

    void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBlock { Tag: "star", DataContext: Track t } && e.ClickCount == 1)
        {
            ToggleFavorite(new[] { t });
            e.Handled = true;
            return;
        }

        dragItem = null;
        dragKeepSelection = false;
        var src = e.OriginalSource as DependencyObject;
        if (FindAncestor<ScrollBar>(src) != null || FindAncestor<GridViewColumnHeader>(src) != null) return;
        var item = FindAncestor<ListViewItem>(src);
        if (item == null) return;
        dragItem = item;
        dragStart = e.GetPosition(List);

        // Clicking an already-selected row would collapse a multi-selection before the drag starts.
        // Hold off: keep the selection now, and collapse it on mouse up if no drag happened.
        if (item.IsSelected && List.SelectedItems.Count > 1 && e.ClickCount == 1
            && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0)
        {
            dragKeepSelection = true;
            item.Focus();
            e.Handled = true;
        }
    }

    void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (dragItem == null || e.LeftButton != MouseButtonState.Pressed || draggingOut) return;
        var d = e.GetPosition(List) - dragStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var tracks = List.SelectedItems.Cast<Track>().ToList();
        if (dragItem.DataContext is Track under && !tracks.Contains(under)) tracks = new() { under };
        dragItem = null;
        dragKeepSelection = false;

        var files = tracks.OrderBy(t => List.Items.IndexOf(t))
                          .Select(t => t.Path).Where(File.Exists).ToArray();
        if (files.Length == 0) { ShowToast("Can't drag: the selected files no longer exist on disk."); return; }

        var data = new DataObject();
        var list = new System.Collections.Specialized.StringCollection();
        list.AddRange(files);
        data.SetFileDropList(list);

        draggingOut = true;
        dragTracks = tracks.Where(t => File.Exists(t.Path)).ToList();
        try { DragDrop.DoDragDrop(List, data, DragDropEffects.Copy | DragDropEffects.Link); }
        catch (Exception ex) { App.Log(ex); }
        finally { draggingOut = false; dragTracks = null; SetDropHighlight(null); }
    }


    void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // A plain click on a row inside a multi-selection (no drag): select just that row.
        if (dragKeepSelection && dragItem?.DataContext is Track t)
        {
            List.SelectedItems.Clear();
            List.SelectedItem = t;
        }
        dragItem = null;
        dragKeepSelection = false;
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !draggingOut && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (draggingOut) return; // dropped back onto our own playlist
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths);
    }

    static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    // ================================================================ buttons

    void Play_Click(object s, RoutedEventArgs e) => PlayPause();
    void Stop_Click(object s, RoutedEventArgs e) => StopPlayback();
    void Prev_Click(object s, RoutedEventArgs e) => PlayPrevious();
    void Next_Click(object s, RoutedEventArgs e) => PlayNext(false);
    void Back_Click(object s, RoutedEventArgs e) => Jump(-settings.JumpBackSeconds);
    void Fwd_Click(object s, RoutedEventArgs e) => Jump(settings.JumpForwardSeconds);
    void Settings_Click(object s, RoutedEventArgs e) => OpenSettings();
    void Pin_Click(object s, RoutedEventArgs e) => ToggleAlwaysOnTop();
    void Mini_Click(object s, RoutedEventArgs e) => EnterMini();
    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
    void FavFilter_Click(object s, RoutedEventArgs e) { settings.FavoritesOnly = !(FavFilterButton.IsChecked == true); ToggleFavFilter(); }

    void Shuffle_Click(object s, RoutedEventArgs e)
    {
        ScheduleSettingsSave();
        settings.Shuffle = ShuffleButton.IsChecked == true;
        shuffleHistory.Clear();
        UpdateShuffleTip();
    }

    void UpdateShuffleTip() => ShuffleButton.ToolTip = settings.Shuffle ? "Shuffle: on" : "Shuffle: off";

    void Repeat_Click(object s, RoutedEventArgs e)
    {
        ScheduleSettingsSave();
        settings.Repeat = settings.Repeat switch { RepeatMode.Off => RepeatMode.All, RepeatMode.All => RepeatMode.One, _ => RepeatMode.Off };
        UpdateRepeatButton();
    }

    void Mute_Click(object s, RoutedEventArgs e)
    {
        settings.Muted = !settings.Muted;
        SetVolume(settings.Volume);
    }

    void Volume_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized) return;
        if (settings.Muted && e.NewValue > e.OldValue) settings.Muted = false;
        SetVolume(e.NewValue);
    }

    void Volume_Wheel(object s, MouseWheelEventArgs e)
    {
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + (e.Delta > 0 ? 5 : -5), 0, 100);
        e.Handled = true;
    }

    void SearchBox_TextChanged(object s, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        searchTerms = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        searchTimer.Stop();
        searchTimer.Start();
    }

    // ================================================================ window

    void OnStateChanged()
    {
        bool max = WindowState == WindowState.Maximized;
        MaxButton.Content = max ? "" : "";
        MaxButton.ToolTip = max ? "Restore" : "Maximize";
        // A borderless maximized window overhangs the screen by the resize frame.
        var f = SystemParameters.WindowResizeBorderThickness;
        RootBorder.Margin = max ? new Thickness(f.Left + 4, f.Top + 4, f.Right + 4, f.Bottom + 4) : new Thickness(0);
        RootBorder.BorderThickness = max ? new Thickness(0) : new Thickness(1);
        UpdatePlayState();
    }

    void RestoreWindow()
    {
        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        if (!double.IsNaN(settings.WindowLeft) && !double.IsNaN(settings.WindowTop))
        {
            var l = settings.WindowLeft; var t = settings.WindowTop;
            bool visible = l + 100 > SystemParameters.VirtualScreenLeft && t + 50 > SystemParameters.VirtualScreenTop
                && l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
                && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50;
            if (visible)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l; Top = t;
            }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (settings.Maximized) WindowState = WindowState.Maximized;
        WaveRow.Height = new GridLength(Math.Max(110, settings.WaveformHeight));
    }

    /// <summary>Copies the window, splitter, sort and column layout into the settings.</summary>
    void CaptureLayout()
    {
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!b.IsEmpty && !double.IsNaN(b.Left))
        {
            settings.WindowLeft = b.Left; settings.WindowTop = b.Top;
            settings.WindowWidth = b.Width; settings.WindowHeight = b.Height;
        }
        settings.Maximized = WindowState == WindowState.Maximized;
        settings.MiniMode = mini != null;
        if (WaveRow.ActualHeight > 0) settings.WaveformHeight = WaveRow.ActualHeight;
        if (settings.ShowCrates && CratesCol.ActualWidth >= 100) settings.CratesWidth = CratesCol.ActualWidth;
        settings.SortColumn = sortColumn;
        settings.SortDescending = sortDesc;
        settings.LastPosition = current != null ? player.Position.TotalSeconds : 0;
        static double W(GridViewColumn c) => double.IsNaN(c.Width) ? c.ActualWidth : c.Width;
        settings.Columns = GridV.Columns.Select(c => new ColumnSetting { Id = columnDefs[c].Id, Visible = true, Width = W(c) })
            .Concat(columns.Values.Where(c => !GridV.Columns.Contains(c))
                .Select(c => new ColumnSetting { Id = columnDefs[c].Id, Visible = false, Width = W(c) }))
            .ToList();
    }

    DispatcherTimer? settingsTimer;

    /// <summary>Saves settings about a second after a change, so nothing depends on a clean exit.</summary>
    void ScheduleSettingsSave()
    {
        if (!IsLoaded) return;
        settingsTimer ??= CreateSettingsTimer();
        settingsTimer.Stop();
        settingsTimer.Start();
    }

    DispatcherTimer CreateSettingsTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => { t.Stop(); CaptureLayout(); Store.SaveSettings(settings); };
        return t;
    }

    /// <summary>Column resizes, reordering and show/hide all trigger a save.</summary>
    void WatchColumnLayout()
    {
        var widthProp = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(GridViewColumn.WidthProperty, typeof(GridViewColumn));
        foreach (var col in columns.Values) widthProp.AddValueChanged(col, (_, _) => ScheduleSettingsSave());
        GridV.Columns.CollectionChanged += (_, _) => ScheduleSettingsSave();
        SizeChanged += (_, _) => ScheduleSettingsSave();
        LocationChanged += (_, _) => ScheduleSettingsSave();
        // The waveform/playlist splitter and the column grips are Thumbs: save when a drag ends.
        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => ScheduleSettingsSave()));
    }

    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        settingsTimer?.Stop();
        CaptureLayout();
        Store.SaveSettings(settings);
        Store.SavePlaylist(tracks.ToList());
        Store.SaveCrates(UserCrates());
        loudnessCts?.Cancel();
        var m = mini;
        mini = null;
        m?.Close();
        tickTimer.Stop();
        waves.Cancel();
        hotkeys?.Dispose();
        player.Dispose();
    }

    void ScheduleSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    void SavePlaylistAsync()
    {
        var snapshot = tracks.ToList();
        Task.Run(() => Store.SavePlaylist(snapshot));
    }

    void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        toastTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(message.Length / 16.0, 3.5, 10));
        toastTimer.Stop();
        toastTimer.Start();
    }
}
