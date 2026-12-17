using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml;
using Claudio.Models;
using Claudio.Services;
using Microsoft.Win32;
using Track = Claudio.Models.Track;

namespace Claudio;

/// <summary>Crates: named lists of tracks from the library, shown in the sidebar, exportable for rekordbox.</summary>
public partial class MainWindow
{
    void LoadCrates()
    {
        crateItems.Add(allCrate);
        foreach (var c in Store.LoadCrates()) crateItems.Add(c);
        CrateList.ItemsSource = crateItems;
        var saved = crateItems.FirstOrDefault(c => !c.IsAll && c.Name == settings.SelectedCrate);
        activeCrate = saved;
        CrateList.SelectedItem = saved ?? allCrate;
        UpdateCrateCounts();
    }

    List<Crate> UserCrates() => crateItems.Where(c => !c.IsAll).ToList();

    void SaveCrates()
    {
        var snapshot = UserCrates().Select(c => new Crate { Name = c.Name, Paths = c.Paths.ToList() }).ToList();
        Task.Run(() => Store.SaveCrates(snapshot));
        UpdateCrateCounts();
    }

    void UpdateCrateCounts()
    {
        allCrate.Count = tracks.Count;
        foreach (var c in crateItems) if (!c.IsAll) c.Count = c.Paths.Count(trackPaths.Contains);
    }

    void CrateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CrateList.SelectedItem is not Crate c) return;
        var next = c.IsAll ? null : c;
        if (next == activeCrate && e.RemovedItems.Count > 0 && e.AddedItems.Count > 0 && e.RemovedItems[0] == e.AddedItems[0]) return;
        activeCrate = next;
        settings.SelectedCrate = next?.Name;
        ScheduleSettingsSave();
        view.Refresh();
        UpdateCount();
        if (current != null && view.Contains(current)) List.ScrollIntoView(current);
    }

    string UniqueCrateName(string name, Crate? except = null)
    {
        string n = name; int i = 2;
        while (crateItems.Any(c => c != except && string.Equals(c.Name, n, StringComparison.CurrentCultureIgnoreCase))) n = $"{name} {i++}";
        return n;
    }

    Crate? NewCrate(IEnumerable<Track>? fill = null)
    {
        var name = DarkDialog.Prompt(this, "New crate", UniqueCrateName("New crate"), "Create");
        if (name == null) return null;
        var c = new Crate { Name = UniqueCrateName(name) };
        if (fill != null) c.Add(fill.Select(t => t.Path));
        crateItems.Add(c);
        SaveCrates();
        if (!settings.ShowCrates) ToggleCrates();
        return c;
    }

    void NewCrate_Click(object sender, RoutedEventArgs e)
    {
        var c = NewCrate();
        if (c != null) CrateList.SelectedItem = c;
    }

    void RenameCrate(Crate c)
    {
        var name = DarkDialog.Prompt(this, "Rename crate", c.Name, "Rename");
        if (name == null || name == c.Name) return;
        c.Name = UniqueCrateName(name, c);
        if (activeCrate == c) { settings.SelectedCrate = c.Name; ScheduleSettingsSave(); UpdateCount(); }
        SaveCrates();
    }

    void DeleteCrate(Crate c)
    {
        if (!DarkDialog.Confirm(this, "Delete crate", $"Delete the crate \"{c.Name}\"?\n\nThe tracks stay in CLAUDIO and on disk. Ctrl+Z brings the crate back.", "Delete crate")) return;
        int index = crateItems.IndexOf(c);
        crateItems.Remove(c);
        if (activeCrate == c) CrateList.SelectedItem = allCrate;
        SaveCrates();
        PushUndo($"Deleted crate {c.Name}", () =>
        {
            crateItems.Insert(Math.Clamp(index, 1, crateItems.Count), c);
            SaveCrates();
        });
        ShowUndoToast();
    }

    void MoveCrate(Crate c, int step)
    {
        int i = crateItems.IndexOf(c), j = i + step;
        if (j < 1 || j >= crateItems.Count) return;
        crateItems.Move(i, j);
        SaveCrates();
    }

    void AddToCrate(Crate c, List<Track> sel)
    {
        int n = c.Add(sel.Select(t => t.Path));
        SaveCrates();
        ShowToast(n == 0 ? $"Already in {c.Name}" : n == 1 ? $"Added {sel[0].DisplayName} to {c.Name}" : $"Added {n:N0} tracks to {c.Name}");
    }

    MenuItem AddToCrateMenu(List<Track> sel)
    {
        var m = new MenuItem { Header = "Add to crate" };
        foreach (var c in UserCrates().Where(c => c != activeCrate))
        {
            var crate = c;
            m.Items.Add(Item(c.Name, () => AddToCrate(crate, sel)));
        }
        if (m.Items.Count > 0) m.Items.Add(new Separator());
        m.Items.Add(Item("New crate…", () =>
        {
            var c = NewCrate(sel);
            if (c != null) ShowToast(sel.Count == 1 ? $"Added {sel[0].DisplayName} to {c.Name}" : $"Added {sel.Count:N0} tracks to {c.Name}");
        }));
        return m;
    }

    void CrateList_RightDown(object sender, MouseButtonEventArgs e)
    {
        var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        var m = new ContextMenu { PlacementTarget = CrateList };
        if (item?.DataContext is Crate { IsAll: false } c)
        {
            m.Items.Add(Item("Rename…", () => RenameCrate(c)));
            m.Items.Add(Item("Move up", () => MoveCrate(c, -1), enabled: crateItems.IndexOf(c) > 1));
            m.Items.Add(Item("Move down", () => MoveCrate(c, 1), enabled: crateItems.IndexOf(c) < crateItems.Count - 1));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Export for rekordbox (XML)…", () => ExportRekordbox(new List<Crate> { c })));
            m.Items.Add(Item("Export as playlist (M3U8)…", () => ExportM3u(c)));
            m.Items.Add(new Separator());
            m.Items.Add(Item("Delete crate…", () => DeleteCrate(c)));
        }
        else
        {
            m.Items.Add(Item("New crate…", () => { var n = NewCrate(); if (n != null) CrateList.SelectedItem = n; }));
            m.Items.Add(Item("Export all crates for rekordbox (XML)…", () => ExportRekordbox(UserCrates()), enabled: UserCrates().Count > 0));
            m.Items.Add(Item("Hide crates", ToggleCrates));
        }
        m.IsOpen = true;
        e.Handled = true;
    }

    // ---------------------------------------------------------------- drag and drop onto a crate

    ListBoxItem? dropHighlight;

    void SetDropHighlight(ListBoxItem? item)
    {
        if (dropHighlight == item) return;
        dropHighlight?.ClearValue(BackgroundProperty);
        dropHighlight = item;
        dropHighlight?.SetResourceReference(BackgroundProperty, "SelectActiveBrush");
    }

    void CrateList_DragOver(object sender, DragEventArgs e)
    {
        var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        bool ok = item?.DataContext is Crate { IsAll: false } && (dragTracks != null || e.Data.GetDataPresent(DataFormats.FileDrop));
        ok |= item?.DataContext is Crate { IsAll: true } && dragTracks == null && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        SetDropHighlight(ok ? item : null);
        e.Handled = true;
    }

    void CrateList_DragLeave(object sender, DragEventArgs e) => SetDropHighlight(null);

    void CrateList_Drop(object sender, DragEventArgs e)
    {
        SetDropHighlight(null);
        e.Handled = true;
        var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is not Crate c) return;
        if (dragTracks != null)
        {
            if (!c.IsAll) AddToCrate(c, dragTracks);
            return;
        }
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths, into: c);
    }

    void ToggleCrates()
    {
        settings.ShowCrates = !settings.ShowCrates;
        ApplyCratesVisibility();
        ScheduleSettingsSave();
    }

    void ApplyCratesVisibility()
    {
        bool show = settings.ShowCrates;
        CratesPanel.Visibility = CratesSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        CratesCol.MinWidth = show ? 120 : 0;
        CratesCol.Width = show ? new GridLength(Math.Clamp(settings.CratesWidth, 120, 360)) : new GridLength(0);
        CratesSplitCol.Width = new GridLength(show ? 4 : 0);
        if (!show && activeCrate != null) CrateList.SelectedItem = allCrate;
        Dispatcher.BeginInvoke(() => FitColumns(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---------------------------------------------------------------- export

    List<Track> TracksOf(Crate c)
    {
        var byPath = tracks.ToDictionary(t => t.Path, StringComparer.OrdinalIgnoreCase);
        return c.Paths.Where(byPath.ContainsKey).Select(p => byPath[p]).ToList();
    }

    static string SafeFileName(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name.Trim().Length == 0 ? "crate" : name.Trim();
    }

    void ExportM3u(Crate c)
    {
        var dlg = new SaveFileDialog
        {
            Title = $"Export {c.Name} as a playlist",
            FileName = SafeFileName(c.Name) + ".m3u8",
            Filter = "M3U8 playlist|*.m3u8",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var sb = new StringBuilder("#EXTM3U\n");
            foreach (var t in TracksOf(c))
            {
                sb.Append("#EXTINF:").Append((int)t.Duration.TotalSeconds).Append(',').Append(t.DisplayName).Append('\n');
                sb.Append(t.Path).Append('\n');
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false));
            ShowToast($"Exported {c.Name}. In rekordbox: File > Import > Import Playlist.");
        }
        catch (Exception ex) { ShowToast("Couldn't export: " + ex.Message); }
    }

    void ExportRekordbox(List<Crate> crates)
    {
        if (crates.Count == 0) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export for rekordbox",
            FileName = crates.Count == 1 ? $"CLAUDIO - {SafeFileName(crates[0].Name)}.xml" : "CLAUDIO crates.xml",
            Filter = "rekordbox XML|*.xml",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            WriteRekordboxXml(dlg.FileName, crates);
            ShowToast("Exported. In rekordbox: Preferences > Advanced > rekordbox xml, pick this file, then import the playlists from \"rekordbox xml\" in the tree.");
        }
        catch (Exception ex) { ShowToast("Couldn't export: " + ex.Message); }
    }

    /// <summary>rekordbox's XML exchange format: a COLLECTION of tracks and a PLAYLISTS tree that refers to them.</summary>
    void WriteRekordboxXml(string file, List<Crate> crates)
    {
        var lists = crates.Select(c => (c, tracks: TracksOf(c))).ToList();
        var all = lists.SelectMany(x => x.tracks).Distinct().ToList();
        var ids = new Dictionary<Track, int>();
        for (int i = 0; i < all.Count; i++) ids[all[i]] = i + 1;

        var ws = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using var w = XmlWriter.Create(file, ws);
        w.WriteStartDocument();
        w.WriteStartElement("DJ_PLAYLISTS");
        w.WriteAttributeString("Version", "1.0.0");
        w.WriteStartElement("PRODUCT");
        w.WriteAttributeString("Name", "CLAUDIO");
        w.WriteAttributeString("Version", typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1");
        w.WriteAttributeString("Company", "Claes Lanng");
        w.WriteEndElement();

        w.WriteStartElement("COLLECTION");
        w.WriteAttributeString("Entries", all.Count.ToString());
        foreach (var t in all)
        {
            w.WriteStartElement("TRACK");
            w.WriteAttributeString("TrackID", ids[t].ToString());
            w.WriteAttributeString("Name", t.DisplayTitle);
            w.WriteAttributeString("Artist", t.Artist);
            w.WriteAttributeString("Album", t.Album);
            w.WriteAttributeString("Kind", KindOf(t.Path));
            long size = 0;
            try { size = new FileInfo(t.Path).Length; } catch { }
            w.WriteAttributeString("Size", size.ToString());
            w.WriteAttributeString("TotalTime", ((int)t.Duration.TotalSeconds).ToString());
            if (t.Bpm > 0) w.WriteAttributeString("AverageBpm", t.Bpm.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            if (t.Key.Length > 0) w.WriteAttributeString("Tonality", t.Key.Trim());
            if (t.Comment.Length > 0) w.WriteAttributeString("Comments", t.Comment);
            if (t.DateAdded != default) w.WriteAttributeString("DateAdded", t.DateAdded.ToString("yyyy-MM-dd"));
            if (t.Bitrate > 0) w.WriteAttributeString("BitRate", t.Bitrate.ToString());
            if (t.SampleRate > 0) w.WriteAttributeString("SampleRate", t.SampleRate.ToString());
            w.WriteAttributeString("Location", RekordboxLocation(t.Path));
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("PLAYLISTS");
        w.WriteStartElement("NODE");
        w.WriteAttributeString("Type", "0");
        w.WriteAttributeString("Name", "ROOT");
        w.WriteAttributeString("Count", "1");
        w.WriteStartElement("NODE");                    // a folder holding the crates
        w.WriteAttributeString("Type", "0");
        w.WriteAttributeString("Name", "CLAUDIO");
        w.WriteAttributeString("Count", lists.Count.ToString());
        foreach (var (c, list) in lists)
        {
            w.WriteStartElement("NODE");
            w.WriteAttributeString("Name", c.Name);
            w.WriteAttributeString("Type", "1");
            w.WriteAttributeString("KeyType", "0");
            w.WriteAttributeString("Entries", list.Count.ToString());
            foreach (var t in list)
            {
                w.WriteStartElement("TRACK");
                w.WriteAttributeString("Key", ids[t].ToString());
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndDocument();
    }

    static string KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp3" => "MP3 File",
        ".wav" => "WAV File",
        ".aif" or ".aiff" => "AIFF File",
        ".flac" => "FLAC File",
        ".m4a" or ".aac" => "M4A File",
        ".ogg" => "OGG File",
        _ => "Audio File",
    };

    /// <summary>"O:\ALT MUSIK\a b.mp3" → "file://localhost/O:/ALT%20MUSIK/a%20b.mp3", the form rekordbox writes.</summary>
    public static string RekordboxLocation(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = full.TrimStart('\\').Split('\\');
            return "file://" + parts[0] + "/" + string.Join("/", parts.Skip(1).Select(Uri.EscapeDataString));
        }
        var segs = full.Split('\\');
        return "file://localhost/" + segs[0] + "/" + string.Join("/", segs.Skip(1).Select(Uri.EscapeDataString));
    }
}
