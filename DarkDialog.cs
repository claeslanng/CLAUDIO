using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Claudio;

/// <summary>Small confirm dialog in the Vinyl look.</summary>
public static class DarkDialog
{
    public static bool Confirm(Window owner, string title, string message, string yes, string no = "Cancel")
    {
        var res = Application.Current.Resources;
        var win = new Window
        {
            Owner = owner,
            Title = title,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = (Brush)res["PanelBrush"],
            Foreground = (Brush)res["TextBrush"],
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            UseLayoutRounding = true,
        };

        bool result = false;
        var yesBtn = new Button { Content = yes, Style = (Style)res["AccentButton"], IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        var noBtn = new Button { Content = no, Style = (Style)res["DialogButton"], IsCancel = true };
        yesBtn.Click += (_, _) => { result = true; win.Close(); };
        noBtn.Click += (_, _) => win.Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(noBtn);
        buttons.Children.Add(yesBtn);

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 400, Foreground = (Brush)res["DimBrush"] });
        panel.Children.Add(buttons);

        win.Content = new Border { BorderBrush = (Brush)res["LineBrush"], BorderThickness = new Thickness(1), Child = panel };
        win.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) win.DragMove(); };
        win.Loaded += (_, _) => noBtn.Focus();
        win.ShowDialog();
        return result;
    }

    /// <summary>Asks for a line of text (e.g. a crate name). Null when cancelled or left empty.</summary>
    public static string? Prompt(Window owner, string title, string initial, string ok)
    {
        var res = Application.Current.Resources;
        var win = new Window
        {
            Owner = owner,
            Title = title,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = (Brush)res["PanelBrush"],
            Foreground = (Brush)res["TextBrush"],
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            UseLayoutRounding = true,
        };

        string? result = null;
        var box = new TextBox { Text = initial, Width = 300, Height = 26, Padding = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
        if (res["TextBox"] is Style tbStyle) box.Style = tbStyle;
        var okBtn = new Button { Content = ok, Style = (Style)res["AccentButton"], IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        var noBtn = new Button { Content = "Cancel", Style = (Style)res["DialogButton"], IsCancel = true };
        okBtn.Click += (_, _) => { result = box.Text.Trim(); win.Close(); };
        noBtn.Click += (_, _) => win.Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(noBtn);
        buttons.Children.Add(okBtn);

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        win.Content = new Border { BorderBrush = (Brush)res["LineBrush"], BorderThickness = new Thickness(1), Child = panel };
        win.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed && e.OriginalSource is not TextBox) win.DragMove(); };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }
}
