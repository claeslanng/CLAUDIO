using System.Globalization;
using Claudio.Models;

namespace Claudio.Services;

public static class TagReader
{
    public static void Read(Track t)
    {
        try
        {
            using var f = TagLib.File.Create(t.Path);
            var tag = f.Tag;

            var artist = Clean(tag.JoinedPerformers);
            if (artist.Length == 0) artist = Clean(tag.JoinedAlbumArtists);
            var title = Clean(tag.Title);
            // Untagged fields fall back to "Artist - Title" from the file name.
            var (fileArtist, fileTitle) = t.NameFromFile();
            t.Artist = artist.Length > 0 ? artist : fileArtist;
            t.Title = title.Length > 0 ? title : fileTitle;
            t.Album = Clean(tag.Album);
            t.Comment = Clean(tag.Comment).Replace("\r", " ").Replace("\n", " ");
            t.Key = Clean(tag.InitialKey);
            t.Bpm = ReadBpm(f);

            var p = f.Properties;
            if (p != null)
            {
                if (p.Duration > TimeSpan.Zero) t.Duration = p.Duration;
                t.Bitrate = p.AudioBitrate;
                t.SampleRate = p.AudioSampleRate;
            }
        }
        catch
        {
            // Unreadable tags: keep the file-name fallback.
        }
        t.TagsLoaded = true;
    }

    static double ReadBpm(TagLib.File f)
    {
        double bpm = f.Tag.BeatsPerMinute;
        if (f.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
        {
            // TBPM may hold decimals ("124.5") that the uint property drops.
            var frame = TagLib.Id3v2.TextInformationFrame.Get(id3, "TBPM", false);
            if (frame != null && double.TryParse(frame.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0)
                bpm = b;
        }
        return Math.Round(bpm, 1);
    }

    /// <summary>The embedded cover picture, decoded small and frozen (safe to make on any thread). Null if none.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? ReadArt(string path, int size = 300)
    {
        try
        {
            using var f = TagLib.File.Create(path);
            var pic = f.Tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? f.Tag.Pictures.FirstOrDefault();
            if (pic == null || pic.Data.Count == 0) return null;
            var img = new System.Windows.Media.Imaging.BitmapImage();
            img.BeginInit();
            img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = size;
            img.StreamSource = new MemoryStream(pic.Data.Data);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    public static void ReadAll(IReadOnlyList<Track> tracks)
    {
        Parallel.ForEach(tracks, new ParallelOptions { MaxDegreeOfParallelism = 2 }, Read);
    }

    /// <summary>The editable fields, as text, for the tag editor.</summary>
    public static Dictionary<string, string> ReadFields(string path)
    {
        var d = new Dictionary<string, string>();
        try
        {
            using var f = TagLib.File.Create(path);
            var tag = f.Tag;
            d[TagField.Artist] = Clean(tag.JoinedPerformers);
            d[TagField.Title] = Clean(tag.Title);
            d[TagField.Album] = Clean(tag.Album);
            d[TagField.Genre] = Clean(tag.JoinedGenres);
            d[TagField.Year] = tag.Year > 0 ? tag.Year.ToString(CultureInfo.InvariantCulture) : "";
            d[TagField.Key] = Clean(tag.InitialKey);
            double bpm = ReadBpm(f);
            d[TagField.Bpm] = bpm > 0 ? Math.Round(bpm).ToString(CultureInfo.InvariantCulture) : "";
            d[TagField.Comment] = Clean(tag.Comment);
        }
        catch { }
        return d;
    }

    /// <summary>Writes only the given fields. Returns the files that couldn't be written, with the reason.</summary>
    public static List<string> Write(IEnumerable<string> paths, IReadOnlyDictionary<string, string> changes)
    {
        var errors = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                using var f = TagLib.File.Create(path);
                var tag = f.Tag;
                foreach (var (field, raw) in changes)
                {
                    var v = raw.Trim();
                    switch (field)
                    {
                        case TagField.Artist: tag.Performers = v.Length > 0 ? new[] { v } : Array.Empty<string>(); break;
                        case TagField.Title: tag.Title = v.Length > 0 ? v : null; break;
                        case TagField.Album: tag.Album = v.Length > 0 ? v : null; break;
                        case TagField.Genre: tag.Genres = v.Length > 0 ? new[] { v } : Array.Empty<string>(); break;
                        case TagField.Year: tag.Year = uint.TryParse(v, out var y) ? y : 0; break;
                        case TagField.Key: tag.InitialKey = v.Length > 0 ? v : null; break;
                        case TagField.Bpm:
                            tag.BeatsPerMinute = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
                                || double.TryParse(v, NumberStyles.Float, CultureInfo.CurrentCulture, out b)
                                ? (uint)Math.Round(b) : 0;
                            break;
                        case TagField.Comment: tag.Comment = v.Length > 0 ? v : null; break;
                    }
                }
                f.Save();
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return errors;
    }

    static string Clean(string? s) => string.IsNullOrWhiteSpace(s) ? "" : s.Trim().Replace('\0', ' ');
}

public static class TagField
{
    public const string Artist = "Artist", Title = "Title", Album = "Album", Genre = "Genre",
        Year = "Year", Key = "Key", Bpm = "BPM", Comment = "Comment";
    public static readonly string[] All = { Artist, Title, Album, Genre, Year, Key, Bpm, Comment };
}
