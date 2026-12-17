using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Claudio.Services;

public enum HotkeyAction { PlayPause, Stop, Next, Previous, JumpBack, JumpForward, ToggleFavorite, VolumeUp, VolumeDown }

public readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public static string Label(HotkeyAction a) => a switch
    {
        HotkeyAction.PlayPause => "Play / Pause",
        HotkeyAction.Stop => "Stop",
        HotkeyAction.Next => "Next track",
        HotkeyAction.Previous => "Previous track",
        HotkeyAction.JumpBack => "Jump back",
        HotkeyAction.JumpForward => "Jump forward",
        HotkeyAction.ToggleFavorite => "Star / unstar playing track",
        HotkeyAction.VolumeUp => "Volume up",
        HotkeyAction.VolumeDown => "Volume down",
        _ => a.ToString(),
    };

    /// <summary>Keys that may be used without a modifier without breaking typing in other apps.</summary>
    public static bool AllowedWithoutModifier(Key k) =>
        (k >= Key.F1 && k <= Key.F24) ||
        k is Key.MediaPlayPause or Key.MediaStop or Key.MediaNextTrack or Key.MediaPreviousTrack
          or Key.Pause or Key.Scroll or Key.VolumeUp or Key.VolumeDown or Key.VolumeMute;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(Key switch
        {
            Key.MediaPlayPause => "Media Play/Pause",
            Key.MediaStop => "Media Stop",
            Key.MediaNextTrack => "Media Next",
            Key.MediaPreviousTrack => "Media Previous",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.PageUp => "Page Up",
            Key.Next => "Page Down",
            >= Key.D0 and <= Key.D9 => ((int)(Key - Key.D0)).ToString(),
            _ => Key.ToString(),
        });
        return string.Join("+", parts);
    }
}

/// <summary>System-wide hotkeys through RegisterHotKey.</summary>
public sealed class HotkeyManager : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    const int WM_HOTKEY = 0x0312;
    readonly HwndSource source;
    readonly Dictionary<int, HotkeyAction> map = new();
    int nextId = 0x2000;

    public event Action<HotkeyAction>? Pressed;

    public HotkeyManager(Window window)
    {
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        source.AddHook(Hook);
    }

    /// <summary>Registers the given hotkeys and returns the ones Windows refused.</summary>
    public List<string> Apply(IReadOnlyDictionary<HotkeyAction, Hotkey> keys)
    {
        Clear();
        var failed = new List<string>();
        foreach (var (action, hk) in keys)
        {
            uint mods = 0;
            if (hk.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= 1;
            if (hk.Modifiers.HasFlag(ModifierKeys.Control)) mods |= 2;
            if (hk.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= 4;
            if (hk.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= 8;
            bool repeats = action is HotkeyAction.JumpBack or HotkeyAction.JumpForward or HotkeyAction.VolumeUp or HotkeyAction.VolumeDown;
            if (!repeats) mods |= 0x4000; // MOD_NOREPEAT
            int id = nextId++;
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(hk.Key);
            if (RegisterHotKey(source.Handle, id, mods, vk)) map[id] = action;
            else failed.Add(hk.ToString());
        }
        return failed;
    }

    public void Clear()
    {
        foreach (var id in map.Keys) UnregisterHotKey(source.Handle, id);
        map.Clear();
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && map.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            Pressed?.Invoke(action);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Clear();
        source.RemoveHook(Hook);
    }
}
