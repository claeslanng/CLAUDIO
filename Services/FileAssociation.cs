using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Claudio.Audio;
using Microsoft.Win32;

namespace Claudio.Services;

public enum AssociationState { Claudio, ClaudioOldIcon, Other }

/// <summary>
/// Registers CLAUDIO with Windows as a player for audio files (current user only).
/// Every format gets its own file type ("CLAUDIO.mp3", "CLAUDIO.flac", …) with its own icon.
/// Windows doesn't let apps make themselves the default silently; the final choice is
/// made by the user in Windows' own "How do you want to open" dialog.
/// </summary>
public static class FileAssociation
{
    /// <summary>The one shared type from earlier versions. Kept so existing defaults keep working.</summary>
    const string LegacyProgId = "CLAUDIO.AudioFile";
    const string CapabilitiesKey = @"Software\CLAUDIO\Capabilities";

    public static string ProgIdFor(string ext) => "CLAUDIO." + ext.TrimStart('.').ToLowerInvariant();

    public static string LabelFor(string ext) => ext.TrimStart('.').ToUpperInvariant();

    static string IconFolder => Path.Combine(AppPaths.Dir, "FileIcons");
    const int IconVersion = 2; // bump when the file-type icons change

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OPENASINFO
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pcszFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pcszClass;
        public int oaifInFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHOpenWithDialog(IntPtr hwnd, ref OPENASINFO info);

    const int OAIF_ALLOW_REGISTRATION = 0x1, OAIF_REGISTER_EXT = 0x2;

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
        return k?.GetValue("CLAUDIO") != null;
    }

    public static void Register(string exe)
    {
        string command = $"\"{exe}\" \"%1\"";
        string appIcon = $"\"{exe}\",0";
        var iconFiles = ExtractIcons();
        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");

        // One file type per format, each with its own icon.
        foreach (var ext in AudioReaderFactory.Extensions)
        {
            using var p = classes.CreateSubKey(ProgIdFor(ext));
            p.SetValue("", $"{LabelFor(ext)} audio file");
            p.SetValue("FriendlyTypeName", $"{LabelFor(ext)} audio file");
            using (var k = p.CreateSubKey("DefaultIcon"))
                k.SetValue("", iconFiles.TryGetValue(ext, out var ico) ? ico : appIcon);
            using (var k = p.CreateSubKey(@"shell\open")) k.SetValue("FriendlyAppName", "CLAUDIO");
            using (var k = p.CreateSubKey(@"shell\open\command")) k.SetValue("", command);

            // Offer the new type in "Open with"; retire the old shared one from that list.
            using var owp = classes.CreateSubKey($@"{ext}\OpenWithProgids");
            owp.SetValue(ProgIdFor(ext), Array.Empty<byte>(), RegistryValueKind.None);
            if (owp.GetValue(LegacyProgId) != null) owp.DeleteValue(LegacyProgId, false);
        }

        // Keep the old shared type working for files that still use it (until you pick again).
        using (var p = classes.CreateSubKey(LegacyProgId))
        {
            p.SetValue("", "Audio file");
            using (var k = p.CreateSubKey("DefaultIcon")) k.SetValue("", appIcon);
            using (var k = p.CreateSubKey(@"shell\open\command")) k.SetValue("", command);
        }

        // The exe's generic entry would offer one shared icon for every format: hide it from
        // the chooser so picking CLAUDIO always uses the per-format type.
        using (var app = classes.CreateSubKey(@"Applications\CLAUDIO.exe"))
        {
            app.SetValue("FriendlyAppName", "CLAUDIO");
            app.SetValue("NoOpenWith", "");
            using (var k = app.CreateSubKey("DefaultIcon")) k.SetValue("", appIcon);
            using (var k = app.CreateSubKey(@"shell\open\command")) k.SetValue("", command);
            app.DeleteSubKeyTree("SupportedTypes", false);
        }

        using (var cap = Registry.CurrentUser.CreateSubKey(CapabilitiesKey))
        {
            cap.SetValue("ApplicationName", "CLAUDIO");
            cap.SetValue("ApplicationDescription", "Light, CPU-friendly music player");
            cap.SetValue("ApplicationIcon", appIcon);
            using var fa = cap.CreateSubKey("FileAssociations");
            foreach (var ext in AudioReaderFactory.Extensions) fa.SetValue(ext, ProgIdFor(ext));
        }
        using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            reg.SetValue("CLAUDIO", CapabilitiesKey);

        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
    }

    /// <summary>Copies the per-format icons out of the app so Windows can show them.</summary>
    static Dictionary<string, string> ExtractIcons()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(IconFolder);
        foreach (var ext in AudioReaderFactory.Extensions)
        {
            var name = ext.TrimStart('.').ToLowerInvariant();
            try
            {
                var res = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/FileIcons/{name}.ico"));
                if (res == null) continue;
                // Versioned file name: Explorer caches icons by path, so a new name forces a reload.
                var file = Path.Combine(IconFolder, $"{name}.v{IconVersion}.ico");
                using (var s = res.Stream)
                using (var fs = File.Create(file)) s.CopyTo(fs);
                result[ext] = file;
            }
            catch (Exception ex) { App.Log(ex); }
        }
        return result;
    }

    public static AssociationState StateFor(string ext)
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice");
        var progId = k?.GetValue("ProgId") as string;
        if (string.Equals(progId, ProgIdFor(ext), StringComparison.OrdinalIgnoreCase)) return AssociationState.Claudio;
        if (string.Equals(progId, LegacyProgId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(progId, @"Applications\CLAUDIO.exe", StringComparison.OrdinalIgnoreCase))
            return AssociationState.ClaudioOldIcon;
        return AssociationState.Other;
    }

    /// <summary>Lets you pick CLAUDIO for one format. Windows 10 only offers its "How do you want
    /// to open" dialog for formats without a chosen default; otherwise it points to Settings,
    /// so we go straight there (Default apps, where "Set defaults by app" lists CLAUDIO's formats).</summary>
    public static void ShowChooser(IntPtr owner, string ext)
    {
        using (var k = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice"))
        {
            if (k?.GetValue("ProgId") != null)
            {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                return;
            }
        }
        try
        {
            // The dialog needs a file of that type; an empty sample file is enough.
            var dir = Path.Combine(Path.GetTempPath(), "CLAUDIO");
            Directory.CreateDirectory(dir);
            var sample = Path.Combine(dir, "Choose CLAUDIO" + ext);
            if (!File.Exists(sample)) File.WriteAllBytes(sample, Array.Empty<byte>());
            var info = new OPENASINFO { pcszFile = sample, oaifInFlags = OAIF_ALLOW_REGISTRATION | OAIF_REGISTER_EXT };
            if (SHOpenWithDialog(owner, ref info) >= 0) return;
        }
        catch (Exception ex) { App.Log(ex); }
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
    }
}
