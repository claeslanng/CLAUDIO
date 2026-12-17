using System.Windows;
using System.Windows.Media;

namespace Claudio.Services;

/// <summary>Colours the waveform view uses, worked out from a theme.</summary>
public sealed record WavePalette(
    Color Bg, Color OvBg, Color Center, Color GridBeat, Color GridBar,
    Color UnPeak, Color UnCore, Color PlPeak, Color PlCore,
    Color UnScope, Color PlScope, Color UnTrace, Color PlTrace, Color UnBody, Color PlBody,
    Color Low, Color Mid, Color High,
    Color Playhead, Color Text, Color Dim, Color Faint, Color Line, Color Marker);

/// <summary>A colour theme. Control and waveform colours are derived from these few base colours.</summary>
public sealed record Theme(
    string Name, bool IsLight,
    Color Bg, Color Panel, Color WaveBg, Color Menu, Color Line,
    Color Text, Color Dim, Color Faint, Color Accent, Color AccentBright,
    Color Low, Color Mid, Color High)
{
    public static readonly Theme[] All =
    {
        new("Vinyl", false, C("#111111"), C("#1B1B1B"), C("#161616"), C("#1E1E1E"), C("#2A2A2A"),
            C("#EEEEEE"), C("#8A8A8A"), C("#555555"), C("#E53935"), C("#FF5247"), C("#E53935"), C("#FFA726"), C("#FFF3DC")),
        new("Midnight", false, C("#0D1117"), C("#161B22"), C("#11161D"), C("#1A2029"), C("#263040"),
            C("#E6EDF3"), C("#8B98A9"), C("#4A5566"), C("#2F81F7"), C("#58A6FF"), C("#2F81F7"), C("#3FC8C8"), C("#E6F6FF")),
        new("Forest", false, C("#0F140F"), C("#172017"), C("#121912"), C("#1A241A"), C("#263526"),
            C("#E4EEDF"), C("#8A9A85"), C("#4C5A48"), C("#43A047"), C("#7BD36A"), C("#2E9E44"), C("#C0CA33"), C("#F1F8E9")),
        new("Amber", false, C("#0E0B06"), C("#17120A"), C("#120E07"), C("#1C160C"), C("#2E2414"),
            C("#FFD9A0"), C("#A58A5E"), C("#5C4A2E"), C("#FF9F1C"), C("#FFB547"), C("#FF6F00"), C("#FFB547"), C("#FFEBC9")),
        new("Neon", false, C("#120F1F"), C("#1B1730"), C("#161229"), C("#211C38"), C("#2F2850"),
            C("#EDE7FF"), C("#9C93C4"), C("#554D7A"), C("#C86BFF"), C("#DA92FF"), C("#7C4DFF"), C("#FF4FD8"), C("#7DF9FF")),
        new("Sunset", false, C("#1A1210"), C("#241915"), C("#1E1512"), C("#2A1E19"), C("#3A2A23"),
            C("#FBE9E1"), C("#B09085"), C("#634A40"), C("#FF6E40"), C("#FF9E80"), C("#FF3D00"), C("#FFAB40"), C("#FFF3E0")),
        new("Steel", false, C("#141618"), C("#1D2023"), C("#181A1D"), C("#202326"), C("#2E3236"),
            C("#F0F2F4"), C("#9097A0"), C("#50565E"), C("#8FA3B0"), C("#FFFFFF"), C("#78909C"), C("#CFD8DC"), C("#FFFFFF")),
        new("Paper", true, C("#F4F1EA"), C("#E9E4D8"), C("#EFEBE2"), C("#FBF9F4"), C("#D3CCBC"),
            C("#2A2824"), C("#6F6A60"), C("#A9A396"), C("#C0392B"), C("#D9442F"), C("#C0392B"), C("#E67E22"), C("#3D6AA8")),
    };

    public static Theme Find(string? name) =>
        All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    public Color Marker => IsLight ? C("#B7860B") : C("#FFC107");

    public WavePalette Wave => new(
        Bg: WaveBg, OvBg: Mix(WaveBg, Bg, 0.6),
        Center: Mix(WaveBg, Text, 0.08), GridBeat: Mix(WaveBg, Text, 0.07), GridBar: Mix(WaveBg, Text, 0.17),
        UnPeak: Mix(WaveBg, Text, 0.22), UnCore: Mix(WaveBg, Text, 0.62),
        PlPeak: Mix(WaveBg, Accent, 0.55), PlCore: AccentBright,
        UnScope: Mix(WaveBg, Text, 0.55), PlScope: AccentBright,
        UnTrace: Mix(WaveBg, Text, 0.85), PlTrace: IsLight ? Mix(Accent, Colors.Black, 0.15) : Mix(AccentBright, Colors.White, 0.2),
        UnBody: Mix(WaveBg, Text, 0.13), PlBody: Mix(WaveBg, Accent, 0.35),
        Low: Low, Mid: Mid, High: High,
        Playhead: Text, Text: Text, Dim: Dim, Faint: Faint, Line: Line, Marker: Marker);

    static ResourceDictionary? current;

    /// <summary>Swaps the app's colours. Everything uses DynamicResource, so it updates live.</summary>
    public void Apply()
    {
        var d = new ResourceDictionary();
        void B(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); d[key] = b; }

        B("BgBrush", Bg);
        B("PanelBrush", Panel);
        B("WaveBgBrush", WaveBg);
        B("MenuBrush", Menu);
        B("LineBrush", Line);
        B("TextBrush", Text);
        B("DimBrush", Dim);
        B("FaintBrush", Faint);
        B("AccentBrush", Accent);
        B("AccentBrightBrush", AccentBright);
        B("StarBrush", IsLight ? C("#E0A800") : C("#FFC107"));
        B("HoverBrush", Mix(Bg, Text, 0.04));
        // Tracks that mix in key with the playing one.
        B("MatchBrush", Mix(Bg, IsLight ? C("#2E9E44") : C("#3DDC6A"), IsLight ? 0.2 : 0.17));
        B("HoverStrongBrush", Mix(Panel, Text, 0.08));
        B("PressedBrush", Mix(Panel, Text, 0.15));
        B("SelectBrush", Mix(Bg, Text, 0.09));
        B("SelectActiveBrush", Mix(Bg, Accent, IsLight ? 0.16 : 0.2));
        B("BorderStrongBrush", Mix(Panel, Text, 0.22));
        B("BorderFocusBrush", Mix(Panel, Text, 0.38));
        B("ControlBrush", Mix(Panel, Text, 0.09));
        B("ThumbBrush", Mix(Bg, Text, 0.16));
        B("ThumbHoverBrush", Mix(Bg, Text, 0.3));
        B("TrackBrush", Mix(Panel, Text, 0.16));
        B("KnobBrush", Mix(Panel, Text, 0.85));
        B("PlayingTextBrush", IsLight ? Colors.Black : Colors.White);
        B("ChromeTextBrush", Mix(Panel, Text, 0.8));
        B("TooltipBrush", Mix(Panel, Text, 0.05));
        B("MenuBorderBrush", Mix(Menu, Text, 0.13));
        B("MenuHighlightBrush", Mix(Menu, Text, 0.09));
        B("HeaderHoverBrush", Mix(Panel, Text, 0.04));
        var corner = new SolidColorBrush(Bg); corner.Freeze();
        d[SystemColors.ControlBrushKey] = corner;

        var merged = Application.Current.Resources.MergedDictionaries;
        if (current != null) merged.Remove(current);
        merged.Insert(0, d);
        current = d;
    }
}
