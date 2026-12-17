using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ClaudioSetup;

/// <summary>Installs CLAUDIO for the current Windows user (no admin rights needed).</summary>
public static class Installer
{
    public const string Version = "1.2.2";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CLAUDIO";

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CLAUDIO");
    public static string AppExe => Path.Combine(InstallDir, "CLAUDIO.exe");
    public static string UninstallerExe => Path.Combine(InstallDir, "Uninstall CLAUDIO.exe");
    static string StartMenuLink => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "CLAUDIO.lnk");
    static string DesktopLink => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CLAUDIO.lnk");
    static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CLAUDIO");

    public static bool IsInstalled => File.Exists(AppExe);
    public static bool HasDesktopShortcut => File.Exists(DesktopLink);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    public static void Install(bool desktopShortcut, Action<string> status)
    {
        status("Closing CLAUDIO if it's running…");
        CloseRunningClaudio();

        status("Copying CLAUDIO…");
        Directory.CreateDirectory(InstallDir);
        var tmp = AppExe + ".new";
        using (var res = typeof(Installer).Assembly.GetManifestResourceStream("CLAUDIO.exe")
                         ?? throw new InvalidOperationException("The installer is missing CLAUDIO.exe."))
        using (var fs = File.Create(tmp))
            res.CopyTo(fs);
        File.Move(tmp, AppExe, true);

        // Keep a copy of this setup as the uninstaller (Settings > Apps uses it).
        var self = Environment.ProcessPath!;
        if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(UninstallerExe), StringComparison.OrdinalIgnoreCase))
            File.Copy(self, UninstallerExe, true);

        status("Adding shortcuts…");
        CreateShortcut(StartMenuLink, AppExe);
        if (desktopShortcut) CreateShortcut(DesktopLink, AppExe);
        else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);

        status("Adding CLAUDIO to Settings > Apps…");
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "CLAUDIO");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "CLAUDIO");
            k.SetValue("DisplayIcon", $"\"{AppExe}\",0");
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{UninstallerExe}\" /uninstall");
            k.SetValue("QuietUninstallString", $"\"{UninstallerExe}\" /uninstall /quiet");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)((new FileInfo(AppExe).Length + new FileInfo(UninstallerExe).Length) / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        status("Registering file types…");
        // CLAUDIO registers its per-format file types itself, pointing at the installed copy.
        using (var p = Process.Start(new ProcessStartInfo(AppExe, "--register") { UseShellExecute = false }))
            p?.WaitForExit(15000);

        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        status("Done.");
    }

    public static void Uninstall(bool removeData)
    {
        CloseRunningClaudio();
        foreach (var link in new[] { StartMenuLink, DesktopLink })
            if (File.Exists(link)) File.Delete(link);

        // File types and app registration that CLAUDIO created.
        using (var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true))
        {
            if (classes != null)
            {
                foreach (var name in classes.GetSubKeyNames())
                {
                    if (name.StartsWith("CLAUDIO.", StringComparison.OrdinalIgnoreCase))
                        classes.DeleteSubKeyTree(name, false);
                    else if (name.StartsWith('.'))
                    {
                        using var owp = classes.OpenSubKey(name + @"\OpenWithProgids", true);
                        if (owp == null) continue;
                        foreach (var v in owp.GetValueNames())
                            if (v.StartsWith("CLAUDIO.", StringComparison.OrdinalIgnoreCase)) owp.DeleteValue(v, false);
                    }
                }
                classes.DeleteSubKeyTree(@"Applications\CLAUDIO.exe", false);
            }
        }
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\CLAUDIO", false);
        using (var reg = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
            reg?.DeleteValue("CLAUDIO", false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

        if (removeData && Directory.Exists(DataDir))
        {
            try { Directory.Delete(DataDir, true); } catch { }
        }

        // The uninstaller may be running from the install folder: delete it once we've exited.
        var cmd = $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{InstallDir}\"";
        Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
    }

    static void CloseRunningClaudio()
    {
        foreach (var p in Process.GetProcessesByName("CLAUDIO"))
        {
            try
            {
                p.CloseMainWindow();
                if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(2000); }
            }
            catch { }
        }
    }

    static void CreateShortcut(string linkPath, string target)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host isn't available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(linkPath);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.IconLocation = target + ",0";
            link.Description = "CLAUDIO - light, CPU-friendly music player";
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}
