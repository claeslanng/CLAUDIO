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
}
