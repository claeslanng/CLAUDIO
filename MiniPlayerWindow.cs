using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using WPath = System.Windows.Shapes.Path;
using Claudio.Audio;
using Claudio.Controls;
using Claudio.Models;
using Claudio.Services;
using Track = Claudio.Models.Track;

namespace Claudio;

/// <summary>A slim always-on-top strip: transport, cover, title, key, BPM, a small waveform and the time left.</summary>
public sealed class MiniPlayerWindow : Window
{
    readonly MainWindow main;
    readonly WaveformView wave = new() { Compact = true };
    readonly WPath playIcon = new();
    readonly Image art = new() { Width = 40, Height = 40, Stretch = Stretch.UniformToFill, Margin = new Thickness(6, 0, 8, 0) };
    readonly TextBlock title = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock bpm = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    readonly Border keyPill = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock keyText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold };
    readonly TextBlock remaining = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), MinWidth = 44, TextAlignment = TextAlignment.Right };
    string lastTime = "";

    public MiniPlayerWindow(MainWindow main, AppSettings s)
    {
        this.main = main;
        Title = "CLAUDIO";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Topmost = true;
        Height = 58; MinHeight = 58; MaxHeight = 58;
        MinWidth = 520;
        Width = Math.Max(MinWidth, s.MiniWidth);
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        UseLayoutRounding = true;
        Icon = main.Icon;
        SetResourceReference(BackgroundProperty, "PanelBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(5, 0, 5, 0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
        });

        if (!double.IsNaN(s.MiniLeft) && !double.IsNaN(s.MiniTop)
            && s.MiniLeft < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60
            && s.MiniLeft + Width > SystemParameters.VirtualScreenLeft + 60
            && s.MiniTop > SystemParameters.VirtualScreenTop - 10
            && s.MiniTop < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = s.MiniLeft; Top = s.MiniTop;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var grid = new Grid { Margin = new Thickness(4, 0, 2, 0) };
        foreach (var w in new[] { GridLength.Auto, GridLength.Auto, new GridLength(170), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });

        var transport = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        transport.Children.Add(IconButton("IconPrev", "Previous  (Ctrl+Left)", () => main.MiniPrevious(), 12));
        var play = IconButton("IconPlay", "Play / Pause  (Space)", () => main.MiniPlayPause(), 15);
        playIcon = (WPath)play.Content;
        transport.Children.Add(play);
        transport.Children.Add(IconButton("IconNext", "Next  (Ctrl+Right)", () => main.MiniNext(), 12));
        grid.Children.Add(transport);

        Grid.SetColumn(art, 1);
        grid.Children.Add(art);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        text.Children.Add(title);
        var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        keyPill.Child = keyText;
        sub.Children.Add(keyPill);
        bpm.SetResourceReference(TextBlock.ForegroundProperty, "DimBrush");
        sub.Children.Add(bpm);
        text.Children.Add(sub);
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        var waveBorder = new Border { Child = wave, Margin = new Thickness(0, 9, 0, 9), ClipToBounds = true };
        Grid.SetColumn(waveBorder, 3);
        grid.Children.Add(waveBorder);
        wave.SeekRequested += sec => main.MiniSeek(sec);

        Grid.SetColumn(remaining, 4);
        grid.Children.Add(remaining);

        var chrome = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        chrome.Children.Add(GlyphButton("", "Full window  (Esc)", () => main.ExitMini()));
        chrome.Children.Add(GlyphButton("", "Close CLAUDIO", () => main.Close()));
        Grid.SetColumn(chrome, 5);
        grid.Children.Add(chrome);

        Content = new Border { Child = grid, BorderThickness = new Thickness(1) }.With(b => b.SetResourceReference(Border.BorderBrushProperty, "LineBrush"));

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not WaveformView && FindButton(e.OriginalSource as DependencyObject) == null)
            {
                try { DragMove(); } catch (InvalidOperationException) { }
            }
        };
        PreviewKeyDown += OnKey;
        LocationChanged += (_, _) => main.MiniMoved(Left, Top, Width);
        SizeChanged += (_, _) => main.MiniMoved(Left, Top, Width);
    }

    static ButtonBase? FindButton(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is ButtonBase b) return b;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    Button IconButton(string geometry, string tip, Action click, double size)
    {
        var path = new WPath { Width = size, Height = size, Stretch = Stretch.Uniform };
        path.SetResourceReference(WPath.DataProperty, geometry);
        path.SetResourceReference(Shape.FillProperty, "TextBrush");
        var b = new Button { Content = path, ToolTip = tip, Width = 32, Height = 32, Style = (Style)FindResource("FlatButton") };
        b.Click += (_, _) => click();
        return b;
    }

    Button GlyphButton(string glyph, string tip, Action click)
    {
        var b = new Button { Content = glyph, ToolTip = tip, Width = 30, Height = 30, FontSize = 11, Style = (Style)FindResource("FlatButton") };
        b.SetResourceReference(FontFamilyProperty, "IconFont");
        b.SetResourceReference(ForegroundProperty, "ChromeTextBrush");
        b.Click += (_, _) => click();
        return b;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Space: main.MiniPlayPause(); break;
            case Key.Left when mods == ModifierKeys.Control: main.MiniPrevious(); break;
            case Key.Right when mods == ModifierKeys.Control: main.MiniNext(); break;
            case Key.Left: main.MiniJump(false); break;
            case Key.Right: main.MiniJump(true); break;
            case Key.Escape: main.ExitMini(); break;
            case Key.M when mods == ModifierKeys.Control: main.ExitMini(); break;
            default: return;
        }
        e.Handled = true;
    }

    public void ApplyTheme(Theme t, WaveformStyle style)
    {
        wave.Palette = t.Wave;
        wave.WaveStyle = style;
        Icon = main.Icon;
    }

    public void SetTrack(Track? t, WaveformData? data, double seconds, BitmapSource? cover)
    {
        wave.SetTrack(data, seconds);
        SetInfo(t);
        SetArt(cover);
    }

    public void SetArt(BitmapSource? cover)
    {
        art.Source = cover;
        art.Visibility = cover == null ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetInfo(Track? t)
    {
        title.Text = t?.DisplayName ?? "CLAUDIO";
        Title = t == null ? "CLAUDIO" : $"{t.DisplayName} — CLAUDIO";
        var k = Camelot.Parse(t?.Key);
        keyPill.Visibility = k == null ? Visibility.Collapsed : Visibility.Visible;
        if (k is { } key)
        {
            keyPill.Background = Camelot.BrushFor(key);
            keyText.Foreground = Camelot.TextOnKey;
            keyText.Text = t!.Key.Trim();
        }
        bpm.Text = t != null && t.Bpm > 0 ? $"{t.BpmText} BPM" : "";
    }

    public void DataUpdated() => wave.DataUpdated();

    public void Tick(double position, double duration)
    {
        wave.SetPosition(position);
        var s = duration > 0 ? "-" + Fmt.Time(Math.Max(0, duration - position)) : "";
        if (s != lastTime) { remaining.Text = s; lastTime = s; }
    }

    public void SetPlaying(bool playing) =>
        playIcon.SetResourceReference(WPath.DataProperty, playing ? "IconPause" : "IconPlay");
}

static class UiExtensions
{
    public static T With<T>(this T o, Action<T> a) { a(o); return o; }
}
