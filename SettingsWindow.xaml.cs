using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Claudio.Services;

namespace Claudio;

public partial class SettingsWindow : Window
{
    readonly AppSettings settings;
    Dictionary<HotkeyAction, Hotkey> edits;
    readonly Dictionary<HotkeyAction, TextBox> boxes = new();

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        this.settings = settings;
        BuildFileTypes();
        edits = new Dictionary<HotkeyAction, Hotkey>(settings.Hotkeys);

        JumpBackBox.Text = settings.JumpBackSeconds.ToString("0.##", CultureInfo.CurrentCulture);
        JumpFwdBox.Text = settings.JumpForwardSeconds.ToString("0.##", CultureInfo.CurrentCulture);
        FollowBox.IsChecked = settings.FollowPlayhead;
        ConfirmTrashBox.IsChecked = settings.ConfirmTrash;

        int row = 0;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            HotkeyGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            var label = new TextBlock { Text = Hotkey.Label(action), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row);
            HotkeyGrid.Children.Add(label);

            var box = new TextBox
            {
                Height = 24,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                Cursor = Cursors.Hand,
                Tag = action,
                IsUndoEnabled = false,
            };
            InputMethod.SetIsInputMethodEnabled(box, false);
            box.PreviewKeyDown += OnHotkeyKey;
            box.GotKeyboardFocus += (_, _) => { box.Text = "Press a key combination…"; };
            box.LostKeyboardFocus += (_, _) => RefreshBox(action);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            HotkeyGrid.Children.Add(box);
            boxes[action] = box;

            var clear = new Button { Content = "", Style = (Style)FindResource("ToolButton"), FontSize = 10, ToolTip = "Clear", Margin = new Thickness(4, 0, 0, 0) };
            clear.Click += (_, _) => { edits.Remove(action); RefreshBox(action); };
            Grid.SetRow(clear, row);
            Grid.SetColumn(clear, 2);
            HotkeyGrid.Children.Add(clear);

            RefreshBox(action);
            row++;
        }
    }

    void RefreshBox(HotkeyAction action)
    {
        var box = boxes[action];
        box.Text = edits.TryGetValue(action, out var hk) ? hk.ToString() : "None";
        box.Foreground = (System.Windows.Media.Brush)FindResource(edits.ContainsKey(action) ? "TextBrush" : "FaintBrush");
    }

    void OnHotkeyKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var box = (TextBox)sender;
        var action = (HotkeyAction)box.Tag;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.ImeProcessed or Key.DeadCharProcessed or Key.None)
            return;

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && key is Key.Back or Key.Delete)
        {
            edits.Remove(action);
            StatusText.Text = "";
            box.Text = "None";
            return;
        }
        if (mods == ModifierKeys.None && key is Key.Escape or Key.Tab)
        {
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, this);
            return;
        }
        if (mods == ModifierKeys.None && !Hotkey.AllowedWithoutModifier(key))
        {
            StatusText.Text = $"Add Ctrl, Alt, Shift or Win to {key}. A single key would stop working in every other app.";
            return;
        }

        var hk = new Hotkey(mods, key);
        StatusText.Text = "";
        foreach (var (other, value) in edits.ToList())
        {
            if (other != action && value == hk)
            {
                edits.Remove(other);
                RefreshBox(other);
                StatusText.Text = $"{hk} moved from \"{Hotkey.Label(other)}\".";
            }
        }
        edits[action] = hk;
        box.Text = hk.ToString();
        box.Foreground = (System.Windows.Media.Brush)FindResource("TextBrush");
    }

    static bool TryParseSeconds(string s, out double v)
    {
        return (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out v)
                || double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
               && v >= 0.5 && v <= 600;
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseSeconds(JumpBackBox.Text, out var back) || !TryParseSeconds(JumpFwdBox.Text, out var fwd))
        {
            StatusText.Text = "Enter jump times between 0.5 and 600 seconds.";
            return;
        }
        settings.JumpBackSeconds = back;
        settings.JumpForwardSeconds = fwd;
        settings.FollowPlayhead = FollowBox.IsChecked == true;
        settings.ConfirmTrash = ConfirmTrashBox.IsChecked == true;
        settings.Hotkeys = edits;
        DialogResult = true;
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    // ---------------------------------------------------------------- file types

    readonly Dictionary<string, (TextBlock Status, Button Button)> fileRows = new();

    /// <summary>One row per format: its icon, who opens it now, and a button to choose CLAUDIO.</summary>
    void BuildFileTypes()
    {
        foreach (var ext in Audio.AudioReaderFactory.Extensions)
        {
            var row = new Grid { Height = 30, Margin = new Thickness(0, 0, 12, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0) };
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(icon, System.Windows.Media.BitmapScalingMode.HighQuality);
            try
            {
                var uri = new Uri($"pack://application:,,,/Assets/FileIcons/{ext.TrimStart('.')}.ico");
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(uri, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                icon.Source = dec.Frames.Where(f => f.PixelWidth >= 32).OrderBy(f => f.PixelWidth).FirstOrDefault() ?? dec.Frames[0];
            }
            catch { }
            var name = new TextBlock { Text = FileAssociation.LabelFor(ext), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
            var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            var button = new Button { Style = (Style)FindResource("DialogButton"), Padding = new Thickness(10, 3, 10, 3), MinWidth = 0, FontSize = 11 };
            var e = ext;
            button.Click += (_, _) => ChooseFor(e);

            Grid.SetColumn(name, 1); Grid.SetColumn(status, 2); Grid.SetColumn(button, 3);
            row.Children.Add(icon); row.Children.Add(name); row.Children.Add(status); row.Children.Add(button);
            FileTypesGrid.Children.Add(row);
            fileRows[ext] = (status, button);
        }
        RefreshFileTypes();
    }

    void RefreshFileTypes()
    {
        foreach (var (ext, (status, button)) in fileRows)
        {
            var state = FileAssociation.StateFor(ext);
            status.Text = state switch
            {
                AssociationState.Claudio => "✓ CLAUDIO",
                AssociationState.ClaudioOldIcon => "Old icon",
                _ => "Other app",
            };
            status.SetResourceReference(TextBlock.ForegroundProperty, state == AssociationState.Claudio ? "AccentBrightBrush" : "DimBrush");
            button.Content = state switch
            {
                AssociationState.Claudio => "Change",
                AssociationState.ClaudioOldIcon => "Update",
                _ => "Use CLAUDIO",
            };
        }
    }

    void ChooseFor(string ext)
    {
        try
        {
            FileAssociation.Register(Environment.ProcessPath!);
            FileAssociation.ShowChooser(new System.Windows.Interop.WindowInteropHelper(this).Handle, ext);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't register CLAUDIO: " + ex.Message;
        }
        RefreshFileTypes();
    }

    void ResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        edits = AppSettings.DefaultHotkeys();
        foreach (var a in boxes.Keys) RefreshBox(a);
        StatusText.Text = "";
    }
}
