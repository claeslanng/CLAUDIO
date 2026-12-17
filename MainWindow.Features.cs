using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Claudio.Audio;
using Claudio.Models;
using Claudio.Services;
using Microsoft.Win32;
using Track = Claudio.Models.Track;

namespace Claudio;

public partial class MainWindow
{
    // ================================================================ keys

    static readonly KeyBrushConverter KeyBrush = new();
    static readonly KeyTextBrushConverter KeyText = new();

    /// <summary>The Key column: a pill in Mixed In Key's Camelot colours.</summary>
    static DataTemplate KeyCellTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetBinding(Border.BackgroundProperty, new Binding(nameof(Track.Key)) { Converter = KeyBrush, Mode = BindingMode.OneWay });
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        border.SetValue(Border.PaddingProperty, new Thickness(5, 0, 5, 1));
        border.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        border.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(Track.Key)) { Mode = BindingMode.OneWay });
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Track.Key)) { Converter = KeyText, Mode = BindingMode.OneWay });
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };
    }

    /// <summary>Marks the tracks that mix in key with the playing one (same key, ±1, or relative major/minor).</summary>
    void UpdateKeyMatches()
    {
        var ck = settings.HighlightKeyMatches && current != null ? Camelot.Parse(current.Key) : null;
        foreach (var t in tracks)
            t.IsKeyMatch = ck is { } k && t != current && Camelot.Parse(t.Key) is { } tk && Camelot.Compatible(k, tk);
    }

    void ToggleKeyMatches()
    {
        settings.HighlightKeyMatches = !settings.HighlightKeyMatches;
        ScheduleSettingsSave();
        UpdateKeyMatches();
        ShowToast(settings.HighlightKeyMatches ? "Tracks that mix in key with the playing one are shown in green" : "Key matches: off");
    }

    // ================================================================ now playing: status bar, cover

    string nowShown = "";

    void UpdateNowPlaying()
    {
        var t = current;
        if (t == null)
        {
            NowText.Text = ""; NowKey.Visibility = Visibility.Collapsed; NowBpm.Text = ""; nowShown = "";
            return;
        }
        UpdateNowTime(force: true);
        var k = Camelot.Parse(t.Key);
        NowKey.Visibility = k == null ? Visibility.Collapsed : Visibility.Visible;
        if (k is { } key) { NowKey.Background = Camelot.BrushFor(key); NowKeyText.Foreground = Camelot.TextOnKey; NowKeyText.Text = t.Key.Trim(); }
        NowBpm.Text = t.Bpm > 0 ? $"{t.BpmText} BPM" : "";
    }

    void UpdateNowTime(bool force = false)
    {
        if (current == null || !player.IsOpen) return;
        var s = $"{(player.IsPlaying ? "▶" : "❚❚")}  {Fmt.Time(player.Position.TotalSeconds)} / {Fmt.Time(player.Duration.TotalSeconds)}";
        if (force || s != nowShown) { NowText.Text = s; nowShown = s; }
    }

    void LoadArt(Track t)
    {
        var path = t.Path;
        Task.Run(() => TagReader.ReadArt(path)).ContinueWith(r =>
        {
            if (current != t) return;
            SetArt(r.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void SetArt(BitmapSource? art)
    {
        currentArt = art;
        ArtImage.Source = art;
        ArtImage.Visibility = art == null ? Visibility.Collapsed : Visibility.Visible;
        mini?.SetArt(art);
    }

    // ================================================================ even volume

    const double TargetLoudness = -9.0;   // dB: about where most club masters sit
    const double MaxBoost = 0.0, MaxCut = 12.0;   // only ever turn loud tracks down: no clipping

    void ApplyTrackGain(Track t)
    {
        loudnessCts?.Cancel();
        trackGainDb = 0;
        if (settings.EvenVolume && t.Loudness < 0) trackGainDb = GainFor(t.Loudness);
        SetVolume(settings.Volume);
        if (!settings.EvenVolume || t.Loudness < 0) return;

        // Not measured yet: measure in the background, then fade to the right level.
        var cts = loudnessCts = new CancellationTokenSource();
        var path = t.Path;
        var thread = new Thread(() =>
        {
            var l = LoudnessMeter.Measure(path, cts.Token);
            if (l == null || cts.IsCancellationRequested) return;
            Dispatcher.BeginInvoke(() =>
            {
                t.Loudness = l.Value;
                ScheduleSave();
                if (current == t && settings.EvenVolume) { trackGainDb = GainFor(l.Value); SetVolume(settings.Volume); }
            });
        }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Loudness" };
        thread.Start();
    }

    static double GainFor(double loudness) => Math.Clamp(TargetLoudness - loudness, -MaxCut, MaxBoost);

    void ToggleEvenVolume()
    {
        settings.EvenVolume = !settings.EvenVolume;
        ScheduleSettingsSave();
        if (current != null) ApplyTrackGain(current);
        else { trackGainDb = 0; SetVolume(settings.Volume); }
        ShowToast(settings.EvenVolume ? "Even out volume: on. Loud masters are turned down to match the rest (each track is measured the first time it plays)" : "Even out volume: off");
    }

    // ================================================================ phrase jumps and drops

    /// <summary>Seconds per beat from the beat grid (needs a BPM tag), or 0.</summary>
    double BeatSeconds() => currentWave is { GridPeriod: > 0 } w ? w.GridPeriod / WaveformData.BinsPerSecond : 0;

    /// <summary>Jumps a phrase (8, 16 or 32 bars) from where you are, landing on the beat.</summary>
    void JumpPhrase(int dir)
    {
        if (!player.IsOpen || current == null) return;
        double beat = BeatSeconds();
        if (beat <= 0) { ShowToast("Jumping by bars needs a BPM in the track's tags"); return; }
        double off = currentWave!.GridOffset / WaveformData.BinsPerSecond;
        double pos = player.Position.TotalSeconds;
        double nearestBeat = off + Math.Round((pos - off) / beat) * beat;
        double target = nearestBeat + dir * settings.PhraseBars * 4 * beat;
        double dur = player.Duration.TotalSeconds;
        if (target < 0) target = Math.Max(0, off);
        if (target > dur - 0.5) { ShowToast("That's past the end of the track"); return; }
        player.Position = TimeSpan.FromSeconds(target);
        Wave.SetPosition(target);
        Tick();
    }

    /// <summary>Finds the next place where the bass comes back in hard after a quieter stretch, on a bar line.</summary>
    void JumpToNextDrop()
    {
        if (!player.IsOpen || currentWave is not { Complete: true } w) { ShowToast("Still reading the track…"); return; }
        int bps = WaveformData.BinsPerSecond;
        double beat = w.GridPeriod > 0 ? w.GridPeriod : bps * 60.0 / 125;   // bins
        double off = w.GridPeriod > 0 ? w.GridOffset : 0;
        int n = Math.Min(w.Count, w.BandLow.Length);
        int beats = (int)((n - off) / beat);
        if (beats < 40) return;

        var e = new double[beats];
        for (int b = 0; b < beats; b++)
        {
            int i0 = (int)(off + b * beat), i1 = Math.Min(n, (int)(off + (b + 1) * beat));
            double s = 0;
            for (int i = i0; i < i1; i++) s += w.BandLow[i];
            e[b] = s / Math.Max(1, i1 - i0);
        }
        double max = e.OrderByDescending(x => x).Skip(beats / 10).FirstOrDefault();   // robust "loud" level
        int nowBeat = (int)((player.Position.TotalSeconds * bps - off) / beat);
        for (int b = Math.Max(16, nowBeat + 8); b + 16 <= beats; b++)
        {
            if (b % 4 != 0) continue;                       // bar lines only
            double pre = 0, bar = 0, post = 0;
            for (int k = 1; k <= 16; k++) pre += e[b - k];
            for (int k = 0; k < 4; k++) bar += e[b + k];
            for (int k = 0; k < 16; k++) post += e[b + k];
            pre /= 16; bar /= 4; post /= 16;
            // The bar right after the line must already hit hard, stay loud, and follow a quieter stretch.
            if (bar > 0.6 * max && post > 0.55 * max && bar > 1.8 * pre)
            {
                double sec = (off + b * beat) / bps;
                player.Position = TimeSpan.FromSeconds(sec);
                Wave.SetPosition(sec);
                Tick();
                ShowToast($"Drop at {Fmt.Time(sec)}");
                return;
            }
        }
        ShowToast("No drop found after this point");
    }

    MenuItem PhraseMenu()
    {
        var m = new MenuItem { Header = "Phrase jump length" };
        foreach (var bars in new[] { 4, 8, 16, 32 })
        {
            int b = bars;
            m.Items.Add(Item($"{b} bars", () => { settings.PhraseBars = b; ScheduleSettingsSave(); UpdateJumpTips(); }, check: settings.PhraseBars == b));
        }
        return m;
    }

    void UpdateJumpTips()
    {
        BackButton.ToolTip = $"Jump back {settings.JumpBackSeconds:0.##} s  (Left)\nShift+Left: back {settings.PhraseBars} bars";
        FwdButton.ToolTip = $"Jump forward {settings.JumpForwardSeconds:0.##} s  (Right)\nShift+Right: forward {settings.PhraseBars} bars\nD: next drop";
    }

    // ================================================================ mini player

    void ToggleMini() { if (mini == null) EnterMini(); else ExitMini(); }

    void EnterMini()
    {
        if (mini != null) return;
        CaptureLayout();
        mini = new MiniPlayerWindow(this, settings);
        mini.ApplyTheme(Theme.Find(settings.Theme), settings.WaveformStyle);
        mini.SetTrack(current, currentWave, player.IsOpen ? player.Duration.TotalSeconds : 0, currentArt);
        mini.SetPlaying(player.IsPlaying);
        mini.Tick(current == null ? 0 : player.Position.TotalSeconds, player.IsOpen ? player.Duration.TotalSeconds : 0);
        mini.Closed += (_, _) => mini = null;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        mini.Show();
        mini.Activate();
        Hide();
        settings.MiniMode = true;
        ScheduleSettingsSave();
        UpdatePlayState();
    }

    public void ExitMini()
    {
        if (mini == null) return;
        var m = mini;
        mini = null;
        Show();
        Activate();
        m.Close();
        settings.MiniMode = false;
        ScheduleSettingsSave();
        UpdatePlayState();
        if (current != null) List.ScrollIntoView(current);
    }

    public void MiniPlayPause() => PlayPause();
    public void MiniNext() => PlayNext(false);
    public void MiniPrevious() => PlayPrevious();
    public void MiniJump(bool forward) => Jump(forward ? settings.JumpForwardSeconds : -settings.JumpBackSeconds);
    public void MiniSeek(double sec) { player.Position = TimeSpan.FromSeconds(sec); Tick(); }

    public void MiniMoved(double left, double top, double width)
    {
        if (double.IsNaN(left)) return;
        settings.MiniLeft = left; settings.MiniTop = top; settings.MiniWidth = width;
        ScheduleSettingsSave();
    }

    // ================================================================ duplicates and missing files

    static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Selects every track that is a second copy (same artist and title, or the same file name).</summary>
    void FindDuplicates()
    {
        var shown = view.Cast<Track>().ToList();
        var seen = new HashSet<string>();
        var dupes = new List<Track>();
        foreach (var t in shown)
        {
            var byTag = t.Artist.Length > 0 ? "t:" + Norm(t.Artist) + "|" + Norm(t.DisplayTitle) : null;
            var byFile = "f:" + Norm(t.FileName);
            bool dup = (byTag != null && !seen.Add(byTag)) | !seen.Add(byFile);
            if (dup) dupes.Add(t);
        }
        List.SelectedItems.Clear();
        foreach (var t in dupes) List.SelectedItems.Add(t);
        if (dupes.Count > 0) List.ScrollIntoView(dupes[0]);
        ShowToast(dupes.Count == 0 ? "No duplicates found"
            : $"Selected {dupes.Count} duplicate{(dupes.Count == 1 ? "" : "s")} (the first copy of each is left unselected). Del removes them from the list.");
    }

    /// <summary>Looks for missing files by name in a folder you pick, and points the tracks at them.</summary>
    async void LocateMissing()
    {
        foreach (var t in tracks) t.IsMissing = !File.Exists(t.Path);
        var missing = tracks.Where(t => t.IsMissing).ToList();
        if (missing.Count == 0) { ShowToast("No missing files"); return; }
        var dlg = new OpenFolderDialog { Title = $"Where are the {missing.Count} missing files now? Pick a folder to search" };
        if (dlg.ShowDialog(this) != true) return;
        ShowToast("Searching…");
        var root = dlg.FolderName;
        var index = await Task.Run(() =>
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    if (AudioReaderFactory.IsSupported(f)) d.TryAdd(Path.GetFileName(f), f);
            }
            catch (Exception ex) { App.Log(ex); }
            return d;
        });
        int found = 0;
        foreach (var t in missing)
        {
            if (!index.TryGetValue(Path.GetFileName(t.Path), out var now) || trackPaths.Contains(now)) continue;
            var old = t.Path;
            trackPaths.Remove(old);
            trackPaths.Add(now);
            t.Path = now;
            t.IsMissing = false;
            foreach (var c in crateItems)
            {
                if (c.IsAll || !c.Contains(old)) continue;
                int i = c.Paths.FindIndex(p => string.Equals(p, old, StringComparison.OrdinalIgnoreCase));
                c.Remove(new[] { old });
                c.Add(new[] { now });
                if (i >= 0) { c.Paths.Remove(now); c.Paths.Insert(Math.Min(i, c.Paths.Count), now); }
            }
            found++;
        }
        if (found > 0) { SaveCrates(); ScheduleSave(); view.Refresh(); UpdateCount(); }
        ShowToast(found == 0 ? "None of the missing files were found there"
            : $"Found {found} of {missing.Count} missing files" + (found < missing.Count ? $". {missing.Count - found} still missing." : ""));
    }

    // ================================================================ update check

    const string UpdateInfoUrl = "https://claeslanng.shop/apps/claudio-version.json";
    const string DownloadPage = "https://claeslanng.shop/apps/#claudio";

    static Version AppVersion => typeof(MainWindow).Assembly.GetName().Version ?? new Version(1, 0);

    async void CheckForUpdate(bool manual)
    {
        if (!manual && (!settings.CheckForUpdates || DateTime.Now - settings.LastUpdateCheck < TimeSpan.FromDays(1))) return;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"CLAUDIO/{AppVersion.ToString(3)}");
            var json = await http.GetStringAsync(UpdateInfoUrl);
            using var doc = JsonDocument.Parse(json);
            var latest = doc.RootElement.GetProperty("version").GetString();
            settings.LastUpdateCheck = DateTime.Now;
            ScheduleSettingsSave();
            if (latest != null && Version.TryParse(latest, out var v) && v > AppVersion)
            {
                updateVersion = latest;
                if (manual || settings.SkippedVersion != latest)
                    ShowToast($"CLAUDIO {latest} is out. Open the menu ☰ to download it.");
            }
            else if (manual) ShowToast($"You have the latest version ({AppVersion.ToString(3)})");
        }
        catch (Exception ex)
        {
            if (manual) ShowToast("Couldn't check for updates: " + ex.Message);
        }
    }

    void OpenDownloadPage()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DownloadPage) { UseShellExecute = true }); }
        catch (Exception ex) { ShowToast("Couldn't open the browser: " + ex.Message); }
    }
}
