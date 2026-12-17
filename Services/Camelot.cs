using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Claudio.Services;

/// <summary>A key on the Camelot wheel: 1–12, A = minor (inner ring), B = major (outer ring).</summary>
public readonly record struct CamelotKey(int Number, bool Major)
{
    public override string ToString() => $"{Number}{(Major ? 'B' : 'A')}";
}

/// <summary>Reads keys in Camelot ("9A"), Open Key ("2m") or musical notation ("Em", "E minor", "F#", "Bbmaj"),
/// colours them like Mixed In Key's wheel, and tells which keys mix together.</summary>
public static class Camelot
{
    // Sampled from the Camelot wheel on mixedinkey.com: [number - 1] = (A ring, B ring).
    static readonly (string A, string B)[] Hex =
    {
        ("#B7FFE3", "#85F2C9"), ("#C4FFBF", "#9EF398"), ("#D4F9AE", "#B8F07F"), ("#DFDEA5", "#D2D47C"),
        ("#F7C5AB", "#F0A37D"), ("#FFB0B8", "#FF828F"), ("#F6AECD", "#F07EB1"), ("#D6A5DE", "#D17EDD"),
        ("#BFA1E4", "#B481FB"), ("#C5C4FE", "#A09FFE"), ("#B7E8FE", "#8ED8FF"), ("#AFFDFB", "#84FCF8"),
    };

    static readonly Brush[] BrushesA = Hex.Select(h => Freeze(h.A)).ToArray();
    static readonly Brush[] BrushesB = Hex.Select(h => Freeze(h.B)).ToArray();
    public static readonly Brush TextOnKey = Freeze("#161616");

    static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static Brush BrushFor(CamelotKey k) => (k.Major ? BrushesB : BrushesA)[k.Number - 1];

    // Pitch class (C = 0) → Camelot number, for minor and major keys.
    static readonly int[] MinorNumber = { 5, 12, 7, 2, 9, 4, 11, 6, 1, 8, 3, 10 };
    static readonly int[] MajorNumber = { 8, 3, 10, 5, 12, 7, 2, 9, 4, 11, 6, 1 };

    public static CamelotKey FromPitch(int pitchClass, bool major) =>
        new(((major ? MajorNumber : MinorNumber)[((pitchClass % 12) + 12) % 12]), major);

    static readonly Dictionary<string, CamelotKey?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static CamelotKey? Parse(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var hit)) return hit;
            var r = ParseCore(key.Trim());
            Cache[key] = r;
            return r;
        }
    }

    static CamelotKey? ParseCore(string s)
    {
        // Camelot "9A", "09B" and Open Key "2m", "5d" (Open Key 1d = C major = 8B).
        int i = 0;
        while (i < s.Length && char.IsDigit(s[i])) i++;
        if (i > 0 && i <= 2 && int.TryParse(s[..i], out int n) && n is >= 1 and <= 12)
        {
            var rest = s[i..].Trim();
            if (rest.Length >= 1)
            {
                char c = char.ToUpperInvariant(rest[0]);
                if (c == 'A') return new(n, false);
                if (c == 'B') return new(n, true);
                if (c == 'M') return new(((n + 6) % 12) + 1, false);  // Open Key minor
                if (c == 'D') return new(((n + 6) % 12) + 1, true);   // Open Key major
            }
            return null;
        }

        // Musical: note letter, optional #/b/♯/♭ ("B-Flat Minor" too), then the mode.
        s = s.Replace("-flat", "b", StringComparison.OrdinalIgnoreCase).Replace(" flat", "b", StringComparison.OrdinalIgnoreCase)
             .Replace("-sharp", "#", StringComparison.OrdinalIgnoreCase).Replace(" sharp", "#", StringComparison.OrdinalIgnoreCase);
        if (s.Length == 0) return null;
        int pc = char.ToUpperInvariant(s[0]) switch
        {
            'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1,
        };
        if (pc < 0) return null;
        int j = 1;
        if (j < s.Length && (s[j] == '#' || s[j] == '♯')) { pc++; j++; }
        else if (j < s.Length && (s[j] == 'b' || s[j] == '♭')) { pc--; j++; }
        if (s[j..].Trim().StartsWith("flat", StringComparison.OrdinalIgnoreCase)) { pc--; j = s.IndexOf("flat", StringComparison.OrdinalIgnoreCase) + 4; }
        else if (s[j..].Trim().StartsWith("sharp", StringComparison.OrdinalIgnoreCase)) { pc++; j = s.IndexOf("sharp", StringComparison.OrdinalIgnoreCase) + 5; }
        var mode = s[j..].Trim().ToLowerInvariant().Replace(" ", "");
        bool major = mode is "" or "maj" or "major" or "dur";
        bool minor = mode is "m" or "min" or "minor" or "mi" or "moll" or "-";
        if (!major && !minor) return null;
        return FromPitch(pc, major);
    }

    /// <summary>Keys that mix in key: the same key, one step around the wheel, or the relative major/minor.</summary>
    public static bool Compatible(CamelotKey a, CamelotKey b)
    {
        if (a.Number == b.Number) return true;
        if (a.Major != b.Major) return false;
        int d = Math.Abs(a.Number - b.Number);
        return d == 1 || d == 11;
    }
}

/// <summary>Key text → its Camelot colour (or no background when the key can't be read).</summary>
public sealed class KeyBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Camelot.Parse(value as string) is { } k ? Camelot.BrushFor(k) : Brushes.Transparent;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Dark text on a coloured key, the normal text colour otherwise.</summary>
public sealed class KeyTextBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Camelot.Parse(value as string) is not null ? Camelot.TextOnKey : DependencyProperty.UnsetValue;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
