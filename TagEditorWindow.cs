using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Claudio.Services;

namespace Claudio;

/// <summary>Edits the tags (ID3 etc.) of one or more files. Only fields you change are written.</summary>
public sealed class TagEditorWindow : Window
{
    readonly Dictionary<string, TextBox> boxes = new();
    readonly Dictionary<string, string> original = new();
    readonly HashSet<string> mixed = new();
    readonly TextBlock status;

    /// <summary>Fields to write, with their new values (filled when you press Save).</summary>
    public Dictionary<string, string> Changes { get; } = new();

    public TagEditorWindow(IReadOnlyList<string> paths)
    {
        Title = "Edit info";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        SetResourceReference(BackgroundProperty, "PanelBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 38, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });

        // Read every file; a field that differs between files is "mixed".
        var all = paths.Select(TagReader.ReadFields).ToList();
        foreach (var field in TagField.All)
        {
            var values = all.Select(d => d.TryGetValue(field, out var v) ? v : "").Distinct().ToList();
            if (values.Count == 1) original[field] = values[0];
            else { original[field] = ""; mixed.Add(field); }
        }

        var root = new StackPanel();
        var titleBar = new Grid { Height = 38 };
        titleBar.Children.Add(new TextBlock
        {
            Text = paths.Count == 1 ? "Edit info" : $"Edit info  ·  {paths.Count} files",
            FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var close = new Button { Content = "", Style = (Style)FindResource("CloseButton"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => DialogResult = false;
        titleBar.Children.Add(close);
        root.Children.Add(titleBar);

        var body = new StackPanel { Margin = new Thickness(18, 0, 18, 18) };
        var file = new TextBlock
        {
            Text = paths.Count == 1 ? paths[0] : "Fields that differ between the files are left alone unless you type something.",
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 0, 0, 12),
        };
        file.SetResourceReference(TextBlock.ForegroundProperty, "DimBrush");
        body.Children.Add(file);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0;
        foreach (var field in TagField.All)
        {
            bool multiLine = field == TagField.Comment;
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(multiLine ? 66 : 32) });
            var label = new TextBlock { Text = field, VerticalAlignment = multiLine ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = new Thickness(0, multiLine ? 7 : 0, 0, 0) };
            Grid.SetRow(label, row);
            grid.Children.Add(label);

            var cell = new Grid();
            var box = new TextBox
            {
                Text = original[field],
                Height = multiLine ? 58 : 24,
                AcceptsReturn = multiLine,
                TextWrapping = multiLine ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalContentAlignment = multiLine ? VerticalAlignment.Top : VerticalAlignment.Center,
                Padding = multiLine ? new Thickness(6, 4, 6, 4) : new Thickness(6, 0, 6, 0),
                Width = field is TagField.Year or TagField.Key or TagField.Bpm ? 110 : double.NaN,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            if (box.Width > 0) box.HorizontalAlignment = HorizontalAlignment.Left;
            cell.Children.Add(box);
            if (mixed.Contains(field))
            {
                var hint = new TextBlock { Text = "(different values)", IsHitTestVisible = false, Margin = new Thickness(8, multiLine ? 5 : 0, 0, 0), VerticalAlignment = multiLine ? VerticalAlignment.Top : VerticalAlignment.Center, FontStyle = FontStyles.Italic };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "FaintBrush");
                box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                cell.Children.Add(hint);
            }
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, 1);
            grid.Children.Add(cell);
            boxes[field] = box;
            row++;
        }
        body.Children.Add(grid);

        status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrightBrush");
        body.Children.Add(status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("DialogButton"), IsCancel = true };
        cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = "Save", Style = (Style)FindResource("AccentButton"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) => Save();
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        body.Children.Add(buttons);
        root.Children.Add(body);

        var border = new Border { BorderThickness = new Thickness(1), Child = root };
        border.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Content = border;
        Loaded += (_, _) => { boxes[TagField.Artist].Focus(); boxes[TagField.Artist].SelectAll(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox { AcceptsReturn: false }) { Save(); e.Handled = true; } };
    }

    void Save()
    {
        foreach (var field in TagField.All)
        {
            var text = boxes[field].Text.Trim();
            if (mixed.Contains(field) && text.Length == 0) continue; // keep each file's own value
            if (text == original[field]) continue;
            if (field is TagField.Year && text.Length > 0 && !uint.TryParse(text, out _))
            { status.Text = "Year must be a number, like 2024."; return; }
            if (field is TagField.Bpm && text.Length > 0 && !double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            { status.Text = "BPM must be a number, like 124."; return; }
            Changes[field] = field == TagField.Bpm ? text.Replace(',', '.') : text;
        }
        DialogResult = true;
    }
}
