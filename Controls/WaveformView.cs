using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Claudio.Audio;
using Claudio.Models;

namespace Claudio.Controls;

/// <summary>
/// Zoomable waveform with an overview strip. The waveform is painted into two bitmaps
/// (unplayed and played colours) only when the view changes; during playback only a
/// clip rectangle and the playhead move, which keeps CPU use tiny.
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    const double OverviewHeight = 40;
    const int Bps = WaveformData.BinsPerSecond;
    const double MinSpanSeconds = 0.25;

    // Waveform colours as packed ARGB for the pixel buffers; set from the theme's palette.
    int Bg, OvBg, GridBeat, GridBar, Center;
    int UnPeak, UnRms, PlPeak, PlRms;          // Classic: dim peak + bright loudness core
    int UnScope, PlScope;                      // Scope: the real signal in one solid colour
    int UnTrace, PlTrace, UnBody, PlBody;      // oscilloscope trace at deep zoom
    Color LowC, MidC, HighC, WaveBgC;          // Spectrum: bass / mids / highs
    Brush BgBrush = Brushes.Black, LineBrush = Brushes.Gray, TextBrush = Brushes.White, DimBrush = Brushes.Gray,
          FaintBrush = Brushes.Gray, LabelBg = Brushes.Black, HoverBrush = Brushes.Yellow, ViewportFill = Brushes.Transparent,
          PlayheadBrush = Brushes.White;
    Pen ViewportPen = new(Brushes.Yellow, 1);

    static int Pack(Color c) => unchecked((int)0xFF000000) | (c.R << 16) | (c.G << 8) | c.B;
    static Brush BrushOf(Color c, byte alpha = 255) => Frozen(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)));

    Services.WavePalette palette = Services.Theme.All[0].Wave;
    public Services.WavePalette Palette
    {
        get => palette;
        set { palette = value; ApplyPalette(); mainDirty = ovDirty = true; InvalidateVisual(); }
    }

    void ApplyPalette()
    {
        var p = palette;
        Bg = Pack(p.Bg); OvBg = Pack(p.OvBg); GridBeat = Pack(p.GridBeat); GridBar = Pack(p.GridBar); Center = Pack(p.Center);
        UnPeak = Pack(p.UnPeak); UnRms = Pack(p.UnCore); PlPeak = Pack(p.PlPeak); PlRms = Pack(p.PlCore);
        UnScope = Pack(p.UnScope); PlScope = Pack(p.PlScope);
        UnTrace = Pack(p.UnTrace); PlTrace = Pack(p.PlTrace); UnBody = Pack(p.UnBody); PlBody = Pack(p.PlBody);
        LowC = p.Low; MidC = p.Mid; HighC = p.High; WaveBgC = p.Bg;
        BgBrush = BrushOf(p.Bg); LineBrush = BrushOf(p.Line); TextBrush = BrushOf(p.Text); DimBrush = BrushOf(p.Dim);
        FaintBrush = BrushOf(p.Faint); LabelBg = BrushOf(p.Bg, 0xD8); PlayheadBrush = BrushOf(p.Playhead);
        HoverBrush = BrushOf(p.Marker, 0xA8); ViewportFill = BrushOf(p.Marker, 0x26);
        ViewportPen = Frozen(new Pen(BrushOf(p.Marker), 1));
    }

    static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface FaceBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    WaveformData? data;
    double duration, position;      // seconds
    double viewStart, viewSpan;     // bins; span <= 0 means "whole track"
    bool mainDirty = true, ovDirty = true;
    WriteableBitmap? mainA, mainB, ovA, ovB;
    int[] bufA = Array.Empty<int>(), bufB = Array.Empty<int>();
    string info = "";

    double hoverX = -1;
    bool hoverOverview;
    bool dragging, dragMoved, dragOverview, suppressClick;
    Point dragStart;
    double dragViewStart;

    public WaveformView()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        ClipToBounds = true;
        Focusable = false;
        ApplyPalette();
    }

    bool follow = true;
    bool followPaused;   // you zoomed/panned away from the playhead: don't yank the view back

    /// <summary>Keep the playhead in view while zoomed in.</summary>
    public bool FollowPlayhead
    {
        get => follow;
        set
        {
            follow = value;
            followPaused = false;
            if (follow) SetPosition(position); // jump to the playhead right away
            InvalidateVisual();
        }
    }

    bool PlayheadInView()
    {
        double pb = position * Bps;
        return pb >= Start && pb <= Start + Span;
    }

    /// <summary>After you zoom or pan: pause following if the playhead is out of view.</summary>
    void UserMovedView()
    {
        if (follow && IsZoomed) followPaused = !PlayheadInView();
    }
    public event Action<double>? SeekRequested;

    WaveformStyle style = WaveformStyle.Classic;
    public WaveformStyle WaveStyle
    {
        get => style;
        set { style = value; mainDirty = ovDirty = true; InvalidateVisual(); }
    }

    /// <summary>Shows a given part of the track (used for previews).</summary>
    public void SetView(double startSeconds, double spanSeconds)
    {
        viewSpan = spanSeconds * Bps;
        viewStart = startSeconds * Bps;
        ClampView();
        mainDirty = true;
        InvalidateVisual();
    }

    public string InfoText
    {
        get => info;
        set { info = value; InvalidateVisual(); }
    }

    public void SetTrack(WaveformData? d, double seconds)
    {
        StopAnimation();
        data = d;
        duration = seconds;
        position = 0;
        viewStart = 0;
        viewSpan = 0;
        mainDirty = ovDirty = true;
        InvalidateVisual();
    }

    /// <summary>Call when the analyzer has added more data.</summary>
    public void DataUpdated()
    {
        if (data != null && data.Complete) duration = Math.Max(duration, data.Count / (double)Bps);
        ClampView();
        mainDirty = ovDirty = true;
        InvalidateVisual();
    }

    public void SetPosition(double seconds)
    {
        position = seconds;
        // Paused because you looked elsewhere: resume once the playhead reaches your view.
        if (followPaused && PlayheadInView()) followPaused = false;
        if (follow && !followPaused && IsZoomed && !dragging && !animating)
        {
            double pb = position * Bps, s = Start, sp = Span;
            if (pb > s + sp * 0.92 || pb < s)
            {
                viewStart = pb - sp * 0.08;
                ClampView();
                mainDirty = true;
            }
        }
        InvalidateVisual();
    }

    double Full => Math.Max(1, data?.TotalBins ?? duration * Bps);
    double Span => viewSpan <= 0 || viewSpan >= Full ? Full : viewSpan;
    double Start => Math.Clamp(viewStart, 0, Math.Max(0, Full - Span));
    bool IsZoomed => Span < Full - 0.5;

    void ClampView() => viewStart = Math.Clamp(viewStart, 0, Math.Max(0, Full - Span));

    public void ResetZoom()
    {
        followPaused = false;
        if (data == null || !IsZoomed) { StopAnimation(); viewStart = 0; viewSpan = 0; mainDirty = true; InvalidateVisual(); return; }
        AnimateTo(Full, toStart: 0);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        mainDirty = ovDirty = true;
    }

    // ---------------------------------------------------------------- rendering

    /// <summary>Mini-player look: one lane showing the whole track, click or drag to seek, no labels.</summary>
    public bool Compact
    {
        get => compact;
        set { compact = value; viewStart = 0; viewSpan = 0; mainDirty = ovDirty = true; InvalidateVisual(); }
    }
    bool compact;

    double OvBand => compact ? 0 : OverviewHeight;   // overview lane + its 1 px separator, at the top

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        double my = OvBand, mh = h - my;
        if (w < 4 || mh < 10) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        dc.DrawRectangle(BgBrush, null, new Rect(0, 0, w, h));

        var d = data;
        if (d == null)
        {
            dc.DrawRectangle(LineBrush, null, new Rect(0, my + mh / 2, w, 1));
            if (!compact) Text(dc, dpi, "Double-click a track to play it", w / 2, my + mh / 2 - 22, FaintBrush, 12, center: true);
            return;
        }

        int pw = Math.Max(1, (int)Math.Round(w * dpi.DpiScaleX));
        int mph = Math.Max(1, (int)Math.Round(mh * dpi.DpiScaleY));
        if (mainA == null || mainA.PixelWidth != pw || mainA.PixelHeight != mph)
        {
            mainA = new WriteableBitmap(pw, mph, 96, 96, PixelFormats.Pbgra32, null);
            mainB = new WriteableBitmap(pw, mph, 96, 96, PixelFormats.Pbgra32, null);
            mainDirty = true;
        }
        if (mainDirty) { Paint(mainA, mainB!, d, Start, Span, Bg, !compact); mainDirty = false; }

        double start = Start, span = Span, full = Full, posBins = position * Bps;
        double oh = OverviewHeight - 1;

        // Top lane: the whole track, with a box around the part shown below.
        if (!compact)
        {
            int oph = Math.Max(1, (int)Math.Round(oh * dpi.DpiScaleY));
            if (ovA == null || ovA.PixelWidth != pw || ovA.PixelHeight != oph)
            {
                ovA = new WriteableBitmap(pw, oph, 96, 96, PixelFormats.Pbgra32, null);
                ovB = new WriteableBitmap(pw, oph, 96, 96, PixelFormats.Pbgra32, null);
                ovDirty = true;
            }
            if (ovDirty) { Paint(ovA, ovB!, d, 0, Full, OvBg, false); ovDirty = false; }
            var ovRect = new Rect(0, 0, w, oh);
            dc.DrawImage(ovA, ovRect);
            double opx = Math.Clamp(posBins / full * w, 0, w);
            if (opx > 0)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, opx, oh)));
                dc.DrawImage(ovB, ovRect);
                dc.Pop();
            }
            if (IsZoomed)
            {
                double x0 = start / full * w, x1 = (start + span) / full * w;
                dc.DrawRectangle(ViewportFill, ViewportPen, new Rect(Math.Floor(x0) + 0.5, 0.5, Math.Max(3, x1 - x0 - 1), oh - 1));
            }
            dc.DrawRectangle(PlayheadBrush, null, new Rect(Math.Min(opx, w - 1), 0, 1, oh));
            dc.DrawRectangle(LineBrush, null, new Rect(0, oh, w, 1));
        }

        // Main lane: unplayed, then played clipped up to the playhead.
        var mainRect = new Rect(0, my, w, mh);
        dc.DrawImage(mainA, mainRect);
        double px = (posBins - start) / span * w;
        double clip = Math.Clamp(px, 0, w);
        if (clip > 0)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, my, clip, mh)));
            dc.DrawImage(mainB, mainRect);
            dc.Pop();
        }
        if (px >= -1 && px <= w + 1) dc.DrawRectangle(PlayheadBrush, null, new Rect(px - 1, my, 2, mh));

        // Hover line with the time under the mouse.
        if (hoverX >= 0 && hoverX <= w && !(dragging && dragMoved && !dragOverview))
        {
            bool inOv = hoverOverview && !compact;
            double sec = hoverOverview ? hoverX / w * full / Bps : (start + hoverX / w * span) / Bps;
            if (inOv) dc.DrawRectangle(HoverBrush, null, new Rect(hoverX, 0, 1, oh));
            else dc.DrawRectangle(HoverBrush, null, new Rect(hoverX, my, 1, mh));
            if (!compact)
            {
                double ly = inOv ? oh + 4 : my + 22;
                bool flip = hoverX > w - 60;
                Text(dc, dpi, Fmt.Time(sec), flip ? hoverX - 6 : hoverX + 6, ly, TextBrush, 11, background: true, right: flip);
            }
        }
        if (compact) return;

        // Labels.
        if (info.Length > 0) Text(dc, dpi, info, 6, my + 4, TextBrush, 11, background: true);
        string status = d.Failed ? "Couldn't read this file's waveform" : !d.Complete ? "Analyzing…" : "";
        if (IsZoomed && follow && followPaused) status = (status.Length > 0 ? status + "   " : "") + "Follow paused";
        if (IsZoomed) status = (status.Length > 0 ? status + "   " : "") + $"{full / span:0.0}×";
        if (status.Length > 0) Text(dc, dpi, status, w - 6, my + 4, DimBrush, 11, background: true, right: true);
        string time = $"{Fmt.Time(position)} / {Fmt.Time(duration)}   -{Fmt.Time(Math.Max(0, duration - position))}";
        Text(dc, dpi, time, w - 6, h - 19, TextBrush, 11, background: true, right: true, bold: true);
    }

    int pw, ph;          // current paint target size
    int[] pa = Array.Empty<int>(), pb = Array.Empty<int>();

    void Paint(WriteableBitmap a, WriteableBitmap b, WaveformData d, double start, double span, int bg, bool main)
    {
        int w = a.PixelWidth, h = a.PixelHeight, n = w * h;
        if (bufA.Length < n) { bufA = new int[n]; bufB = new int[n]; }
        pw = w; ph = h; pa = bufA; pb = bufB;
        Array.Fill(bufA, bg, 0, n);
        Array.Fill(bufB, bg, 0, n);

        var peaks = d.Peaks; var rms = d.Rms; var lo = d.BandLow; var mi = d.BandMid; var hi = d.BandHigh;
        int count = Math.Min(d.Count, Math.Min(Math.Min(peaks.Length, rms.Length), Math.Min(lo.Length, Math.Min(mi.Length, hi.Length))));
        float inv = 1f / Math.Max(d.Max, 1e-4f);
        float invLo = 1f / Math.Max(d.MaxLow, 1e-4f), invMi = 1f / Math.Max(d.MaxMid, 1e-4f), invHi = 1f / Math.Max(d.MaxHigh, 1e-4f);
        var dmn = d.DetailMin; var dmx = d.DetailMax;
        int dcount = Math.Min(d.DetailCount, Math.Min(dmn.Length, dmx.Length));
        float dinv = 1f / Math.Max(1, d.DetailMaxAbs);

        int mid = h / 2;
        double amp = h / 2.0 - 1;
        for (int x = 0; x < w; x++) { bufA[mid * w + x] = Center; bufB[mid * w + x] = Center; }

        // Beat grid (main view, zoomed in enough to be useful).
        if (main && d.GridPeriod > 0 && span < Bps * 48)
        {
            double period = d.GridPeriod;
            long k0 = (long)Math.Ceiling((start - d.GridOffset) / period);
            for (long k = k0; ; k++)
            {
                double pos = d.GridOffset + k * period;
                if (pos > start + span) break;
                int x = (int)((pos - start) / span * w);
                if (x < 0 || x >= w) continue;
                int col = k % 4 == 0 ? GridBar : GridBeat;
                for (int y = 0; y < h; y++) { bufA[y * w + x] = col; bufB[y * w + x] = col; }
            }
        }

        double bpp = span / w;                          // overview bins per pixel
        double R = WaveformData.DetailRatio;
        double ds = start * R, dbpp = bpp * R;          // detail bins per pixel
        bool deep = main && dbpp < 3;                   // oscilloscope trace
        // Zoomed in past the overview's resolution: every style switches to the detail layer.
        bool signedView = style == WaveformStyle.Scope || (main && bpp < 2);
        bool bars = style == WaveformStyle.Bars && !signedView;
        int prevTop = -1, prevBot = -1;
        float bP = 0, bQ = 0;

        for (int x = 0; x < w; x++)
        {
            // ---- overview values for this column
            float P, Q, L, M, H;
            if (bars)
            {
                int phase = x % 4;
                if (phase == 3) continue; // gap between bars
                if (phase == 0)
                {
                    SampleOverview(start, bpp, x, x + 3, count, peaks, rms, lo, mi, hi, out bP, out bQ, out _, out _, out _);
                }
                P = bP; Q = bQ; L = M = H = 0;
            }
            else SampleOverview(start, bpp, x, x + 1, count, peaks, rms, lo, mi, hi, out P, out Q, out L, out M, out H);
            P = Math.Min(1f, P * inv);
            Q = Math.Min(P, Q * inv);
            L = Math.Min(1f, L * invLo); M = Math.Min(1f, M * invMi); H = Math.Min(1f, H * invHi);

            // ---- signed detail values, when needed and analysed
            bool hasSigned = false;
            float smin = 0, smax = 0;
            if (signedView || deep)
                hasSigned = SampleDetail(ds, dbpp, x, dcount, dmn, dmx, dinv, out smin, out smax);

            if (deep && hasSigned)
            {
                int top = Y(mid, amp, smax), bot = Y(mid, amp, smin);
                int tTop = top, tBot = bot;
                if (prevTop >= 0)
                {
                    // Join to the previous column so the trace is one continuous line.
                    if (tTop > prevBot) tTop = prevBot;
                    if (tBot < prevTop) tBot = prevTop;
                }
                if (tBot - tTop < 1) tBot = tTop + 1;
                prevTop = top; prevBot = bot;
                int unT = UnTrace, plT = PlTrace;
                if (style == WaveformStyle.Spectrum) { unT = MixBands(L, M, H, false); plT = MixBands(L, M, H, true); }
                else if (style == WaveformStyle.Rgb) { unT = RgbBands(L, M, H, false); plT = RgbBands(L, M, H, true); }
                Fill(x, Math.Min(mid, tTop), Math.Max(mid, tBot), UnBody, PlBody);
                Fill(x, tTop, tBot, unT, plT);
                continue;
            }
            prevTop = prevBot = -1;
            if (P <= 0 && !hasSigned) continue;

            switch (style)
            {
                case WaveformStyle.Spectrum:
                case WaveformStyle.Rgb:
                {
                    // Height = real waveform; colour = frequency mix.
                    // Spectrum: theme-style warm colours. RGB: bass red, mids green, highs blue, mixed like light.
                    bool rgb = style == WaveformStyle.Rgb;
                    int pl = rgb ? RgbBands(L, M, H, true) : MixBands(L, M * 0.8f, H * 0.7f, true);
                    int un = rgb ? RgbBands(L, M, H, false) : MixBands(L, M * 0.8f, H * 0.7f, false);
                    int plOuter = Shade(pl, 0.55f), unOuter = Shade(un, 0.55f);
                    if (hasSigned)
                    {
                        int top = Y(mid, amp, smax), bot = Y(mid, amp, smin);
                        Fill(x, top, bot, unOuter, plOuter);
                        Fill(x, Math.Max(top, (int)(mid - Q * amp)), Math.Min(bot, (int)(mid + Q * amp)), un, pl);
                    }
                    else
                    {
                        SymFill(x, mid, amp, P, unOuter, plOuter);
                        SymFill(x, mid, amp, Q, un, pl);
                    }
                    break;
                }

                case WaveformStyle.Scope:
                    if (hasSigned) Fill(x, Y(mid, amp, smax), Y(mid, amp, smin), UnScope, PlScope);
                    else SymFill(x, mid, amp, P, UnScope, PlScope);
                    break;

                default: // Classic and Bars
                    if (hasSigned)
                    {
                        int top = Y(mid, amp, smax), bot = Y(mid, amp, smin);
                        Fill(x, top, bot, UnPeak, PlPeak);
                        int qt = Math.Max(top, (int)(mid - Q * amp)), qb = Math.Min(bot, (int)(mid + Q * amp));
                        Fill(x, qt, qb, UnRms, PlRms);
                    }
                    else
                    {
                        SymFill(x, mid, amp, P, UnPeak, PlPeak);
                        SymFill(x, mid, amp, Q, UnRms, PlRms);
                    }
                    break;
            }
        }

        var rect = new Int32Rect(0, 0, w, h);
        a.WritePixels(rect, bufA, w * 4, 0);
        b.WritePixels(rect, bufB, w * 4, 0);
    }

    static int Y(int mid, double amp, float v) => (int)Math.Round(mid - Math.Clamp(v, -1f, 1f) * amp);

    void Fill(int x, int top, int bot, int un, int pl)
    {
        if (top > bot) (top, bot) = (bot, top);
        top = Math.Max(0, top); bot = Math.Min(ph - 1, bot);
        for (int y = top; y <= bot; y++) { int i = y * pw + x; pa[i] = un; pb[i] = pl; }
    }

    void SymFill(int x, int mid, double amp, float v, int un, int pl)
    {
        if (v <= 0) return;
        Fill(x, (int)(mid - v * amp), (int)(mid + v * amp), un, pl);
    }

    static void SampleOverview(double start, double bpp, int x0, int x1, int count,
        float[] peaks, float[] rms, float[] lo, float[] mi, float[] hi,
        out float P, out float Q, out float L, out float M, out float H)
    {
        P = Q = L = M = H = 0;
        if (bpp >= 1)
        {
            int i0 = (int)(start + x0 * bpp), i1 = (int)(start + x1 * bpp);
            if (i1 <= i0) i1 = i0 + 1;
            if (i1 > count) i1 = count;
            for (int i = Math.Max(0, i0); i < i1; i++)
            {
                if (peaks[i] > P) P = peaks[i];
                if (rms[i] > Q) Q = rms[i];
                if (lo[i] > L) L = lo[i];
                if (mi[i] > M) M = mi[i];
                if (hi[i] > H) H = hi[i];
            }
        }
        else
        {
            // Past one bin per pixel: interpolate for a smooth shape.
            double f = start + ((x0 + x1) * 0.5) * bpp - 0.5;
            int i = (int)Math.Floor(f);
            float t = (float)(f - i);
            P = Lerp(peaks, i, t, count); Q = Lerp(rms, i, t, count);
            L = Lerp(lo, i, t, count); M = Lerp(mi, i, t, count); H = Lerp(hi, i, t, count);
        }
    }

    static bool SampleDetail(double ds, double dbpp, int x, int dcount, short[] mn, short[] mx, float dinv,
        out float smin, out float smax)
    {
        smin = smax = 0;
        if (dbpp >= 1)
        {
            int i0 = (int)(ds + x * dbpp), i1 = (int)(ds + (x + 1) * dbpp);
            if (i1 <= i0) i1 = i0 + 1;
            if (i0 < 0 || i1 > dcount) return false;
            int lo = short.MaxValue, hi = short.MinValue;
            for (int i = i0; i < i1; i++)
            {
                if (mn[i] < lo) lo = mn[i];
                if (mx[i] > hi) hi = mx[i];
            }
            smin = lo * dinv; smax = hi * dinv;
            return true;
        }
        double f = ds + (x + 0.5) * dbpp - 0.5;
        int j = (int)Math.Floor(f);
        if (j < 0 || j + 1 >= dcount) return false;
        float t = (float)(f - j);
        smin = (mn[j] + (mn[j + 1] - mn[j]) * t) * dinv;
        smax = (mx[j] + (mx[j + 1] - mx[j]) * t) * dinv;
        return true;
    }

    /// <summary>Fades a colour towards the waveform background (works for dark and light themes).</summary>
    int Shade(int argb, float k)
    {
        float t = 1 - k;
        int r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
        r = (int)(r + (WaveBgC.R - r) * t); g = (int)(g + (WaveBgC.G - g) * t); b = (int)(b + (WaveBgC.B - b) * t);
        return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
    }

    /// <summary>
    /// The classic DJ "RGB / EQ" colouring: bass = red, mids = green, highs = blue, added like light.
    /// Bass + mids = yellow (melodic bassline), mids + highs = cyan (vocals), bass + highs = violet
    /// (beat), all three = pink/white (busy parts like a chorus). Each band is already normalised to
    /// its own maximum over the track, so quiet bands still get their share of colour.
    /// </summary>
    int RgbBands(float l, float m, float h, bool played)
    {
        float mx = Math.Max(l, Math.Max(m, h));
        if (mx <= 1e-3f) return played ? PlTrace : UnTrace;
        // Relative strength of each band, sharpened so a dominant band clearly wins.
        float r = MathF.Pow(l / mx, 1.8f), g = MathF.Pow(m / mx, 1.8f), b = MathF.Pow(h / mx, 1.8f);
        // Vivid primaries (pure 255/0/0 etc. look harsh on screen).
        float R = 255 * r + 40 * g + 60 * b;
        float G = 40 * r + 235 * g + 110 * b;
        float B = 40 * r + 70 * g + 255 * b;
        float top = Math.Max(R, Math.Max(G, B));
        int c = unchecked((int)0xFF000000) | ((int)(R / top * 255) << 16) | ((int)(G / top * 255) << 8) | (int)(B / top * 255);
        return played ? c : Shade(c, 0.5f);
    }

    int MixBands(float l, float m, float h, bool played)
    {
        // Sharpen the mix so a dominant band clearly wins the colour.
        l *= l; m *= m; h *= h;
        float s = l + m + h;
        if (s <= 1e-4f) return played ? PlTrace : UnTrace;
        int r = (int)((LowC.R * l + MidC.R * m + HighC.R * h) / s);
        int g = (int)((LowC.G * l + MidC.G * m + HighC.G * h) / s);
        int b = (int)((LowC.B * l + MidC.B * m + HighC.B * h) / s);
        int c = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        return played ? c : Shade(c, 0.42f);
    }

    static float Lerp(float[] arr, int i, float t, int count)
    {
        float v0 = i >= 0 && i < count ? arr[i] : 0;
        float v1 = i + 1 >= 0 && i + 1 < count ? arr[i + 1] : 0;
        return v0 + (v1 - v0) * t;
    }

    void Text(DrawingContext dc, DpiScale dpi, string s, double x, double y, Brush brush, double size,
        bool background = false, bool right = false, bool center = false, bool bold = false)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            bold ? FaceBold : Face, size, brush, dpi.PixelsPerDip);
        if (right) x -= ft.Width;
        if (center) x -= ft.Width / 2;
        if (background) dc.DrawRoundedRectangle(LabelBg, null, new Rect(x - 4, y - 1, ft.Width + 8, ft.Height + 2), 2, 2);
        dc.DrawText(ft, new Point(x, y));
    }

    // ---------------------------------------------------------------- mouse

    bool InOverview(Point p) => compact || p.Y < OverviewHeight;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (data == null) return;
        var p = e.GetPosition(this);
        bool ov = InOverview(p);
        if (e.ClickCount == 2 && !ov && !compact)
        {
            suppressClick = true;
            ResetZoom();
            e.Handled = true;
            return;
        }
        StopAnimation();
        dragging = true;
        dragMoved = false;
        suppressClick = false;
        dragOverview = ov;
        dragStart = p;
        dragViewStart = Start;
        CaptureMouse();
        if (ov) SeekFromOverview(p.X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        hoverX = p.X;
        hoverOverview = InOverview(p);
        Cursor = hoverOverview || compact ? Cursors.Hand : (dragging && dragMoved ? Cursors.SizeWE : Cursors.Arrow);
        if (dragging)
        {
            if (dragOverview) SeekFromOverview(p.X);
            else
            {
                double dx = p.X - dragStart.X;
                if (Math.Abs(dx) > 3) dragMoved = true;
                if (dragMoved && IsZoomed)
                {
                    viewStart = dragViewStart - dx / ActualWidth * Span;
                    ClampView();
                    UserMovedView();
                    mainDirty = true;
                }
            }
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        var p = e.GetPosition(this);
        if (!dragOverview && !dragMoved && !suppressClick)
            Seek((Start + Math.Clamp(p.X / ActualWidth, 0, 1) * Span) / Bps);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        hoverX = -1;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (data == null || compact) return;
        var p = e.GetPosition(this);
        double f = Math.Clamp(p.X / ActualWidth, 0, 1);
        // Keep the spot under the mouse still; successive wheel steps build on where the zoom is heading.
        double fromSpan = Span;
        double baseSpan = animating ? animToSpan : fromSpan;
        double ns = baseSpan * Math.Pow(0.8, e.Delta / 120.0);
        ns = Math.Clamp(ns, Math.Min(Full, MinSpanSeconds * Bps), Full);
        AnimateTo(ns, anchorFraction: f, anchorBin: Start + f * fromSpan);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- smooth zoom

    const double ZoomMs = 160;
    bool animating;
    double animFromSpan, animToSpan, animFromStart, animToStart, animAnchorF, animAnchorBin;
    bool animAnchored;
    DateTime animStartTime;

    /// <summary>Glides the view to a new span: around a fixed point (wheel) or to a given start (reset).</summary>
    void AnimateTo(double toSpan, double anchorFraction = 0, double anchorBin = 0, double? toStart = null)
    {
        animFromSpan = Span;
        animFromStart = Start;
        animToSpan = toSpan;
        animAnchored = toStart == null;
        animAnchorF = anchorFraction;
        animAnchorBin = anchorBin;
        animToStart = toStart ?? anchorBin - anchorFraction * toSpan;
        animStartTime = DateTime.UtcNow;
        if (!animating)
        {
            animating = true;
            CompositionTarget.Rendering += OnAnimFrame;
        }
    }

    void StopAnimation()
    {
        if (!animating) return;
        animating = false;
        CompositionTarget.Rendering -= OnAnimFrame;
    }

    void OnAnimFrame(object? sender, EventArgs e)
    {
        double t = Math.Clamp((DateTime.UtcNow - animStartTime).TotalMilliseconds / ZoomMs, 0, 1);
        double k = 1 - Math.Pow(1 - t, 3);                       // ease out
        // Interpolate the span in log space: zooming feels even at every level.
        double span = Math.Exp(Math.Log(animFromSpan) + (Math.Log(animToSpan) - Math.Log(animFromSpan)) * k);
        viewSpan = span;
        viewStart = animAnchored ? animAnchorBin - animAnchorF * span : animFromStart + (animToStart - animFromStart) * k;
        ClampView();
        mainDirty = true;
        InvalidateVisual();
        if (t >= 1)
        {
            StopAnimation();
            if (!IsZoomed) { viewSpan = 0; followPaused = false; }
            else UserMovedView();
        }
    }

    void SeekFromOverview(double x)
    {
        double sec = Math.Clamp(x / ActualWidth, 0, 1) * Full / Bps;
        if (IsZoomed)
        {
            viewStart = sec * Bps - Span / 2;
            ClampView();
            mainDirty = true;
        }
        Seek(sec);
    }

    void Seek(double sec)
    {
        position = Math.Clamp(sec, 0, Math.Max(0, duration));
        followPaused = false; // you clicked where you want to be: follow from here
        SeekRequested?.Invoke(position);
        InvalidateVisual();
    }
}
