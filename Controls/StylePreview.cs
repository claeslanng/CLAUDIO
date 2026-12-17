using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Claudio.Audio;
using Claudio.Models;
using Claudio.Services;

namespace Claudio.Controls;

/// <summary>Renders every waveform style at several zoom levels into one PNG
/// (CLAUDIO.exe --render-styles "track.mp3" "out.png").</summary>
public static class StylePreview
{
    static readonly (WaveformStyle Style, string Name, string Note)[] Styles =
    {
        (WaveformStyle.Classic, "1  Classic", "dim peaks + bright loudness core; real signal when zoomed"),
        (WaveformStyle.Scope, "2  Scope", "the real signal at every zoom, like a DAW / oscilloscope"),
        (WaveformStyle.Spectrum, "3  Spectrum", "warm 3-band colours from the theme"),
        (WaveformStyle.Rgb, "4  RGB", "bass red, mids green, highs blue, mixed like light (Serato/Traktor/VDJ style)"),
        (WaveformStyle.Bars, "5  Bars", "separated bars; real signal when zoomed"),
    };

    static readonly (string Label, double Seconds)[] Zooms =
    {
        ("Whole track", 0), ("8 seconds", 8), ("1.5 seconds", 1.5), ("0.3 seconds (max zoom)", 0.3),
    };

    public static void Render(string audioPath, string outPng)
    {
        var track = new Track { Path = audioPath };
        track.ApplyFileNameFallback();
        TagReader.Read(track);
        var data = WaveformService.AnalyzeNow(audioPath, track.Bpm);
        double dur = data.Count / (double)WaveformData.BinsPerSecond;

        // Centre the zoomed views on the loudest bass hit around 40 % into the track.
        double tc = FindKick(data, dur * 0.4);

        const int pw = 470, ph = 150, gap = 12, rowHead = 26, top = 54;
        int width = gap + Zooms.Length * (pw + gap);
        int height = top + Styles.Length * (rowHead + ph + gap);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0C)), null, new Rect(0, 0, width, height));
            Text(dc, $"CLAUDIO waveform styles  ·  {track.DisplayName}", gap, 10, 15, Brushes.White, true);
            for (int z = 0; z < Zooms.Length; z++)
                Text(dc, Zooms[z].Label, gap + z * (pw + gap), 34, 12, Gray(0x9A), false);

            for (int s = 0; s < Styles.Length; s++)
            {
                double y = top + s * (rowHead + ph + gap);
                Text(dc, Styles[s].Name, gap, y + 4, 14, Brushes.White, true);
                Text(dc, "—  " + Styles[s].Note, gap + 110, y + 6, 12, Gray(0x9A), false);
                for (int z = 0; z < Zooms.Length; z++)
                {
                    var view = new WaveformView { WaveStyle = Styles[s].Style };
                    view.SetTrack(data, dur);
                    view.DataUpdated();
                    double span = Zooms[z].Seconds;
                    if (span > 0) view.SetView(tc - span * 0.5, span);
                    view.SetPosition(tc);
                    view.Measure(new Size(pw, ph));
                    view.Arrange(new Rect(0, 0, pw, ph));
                    view.UpdateLayout();
                    var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(view);
                    dc.DrawImage(rtb, new Rect(gap + z * (pw + gap), y + rowHead, pw, ph));
                }
            }
        }

        var sheet = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(sheet));
        using var fs = File.Create(outPng);
        enc.Save(fs);
    }

    static double FindKick(WaveformData d, double around)
    {
        int c = (int)(around * WaveformData.BinsPerSecond), r = WaveformData.BinsPerSecond * 4;
        int best = c;
        float bestV = -1;
        for (int i = Math.Max(1, c - r); i < Math.Min(d.Count, c + r); i++)
        {
            float v = d.BandLow[i] - d.BandLow[i - 1];
            if (v > bestV) { bestV = v; best = i; }
        }
        return best / (double)WaveformData.BinsPerSecond + 0.02;
    }

    static Brush Gray(byte v) => new SolidColorBrush(Color.FromRgb(v, v, v));

    static void Text(DrawingContext dc, string s, double x, double y, double size, Brush b, bool bold)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, b, 1.0);
        dc.DrawText(ft, new Point(x, y));
    }
}
