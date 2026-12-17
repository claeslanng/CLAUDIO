using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace ClaudioSetup;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
        bool quiet = args.Any(a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase) || a.Equals("/silent", StringComparison.OrdinalIgnoreCase));
        if (quiet)
        {
            try
            {
                if (uninstall) Installer.Uninstall(removeData: false);
                else Installer.Install(desktopShortcut: true, _ => { });
                return 0;
            }
            catch { return 1; }
        }
        var app = new Application();
        app.Resources.MergedDictionaries.Add(Styles.Load());
        return app.Run(new SetupWindow(uninstall));
    }
}

/// <summary>Setup / uninstall window in CLAUDIO's Vinyl look.</summary>
public sealed class SetupWindow : Window
{
    readonly bool uninstallMode;
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    readonly CheckBox desktopBox = new() { Content = "Add a desktop icon", Margin = new Thickness(0, 10, 0, 0) };
    readonly CheckBox launchBox = new() { Content = "Start CLAUDIO when done", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
    readonly CheckBox removeDataBox = new() { Content = "Also remove my playlist, settings and waveform cache", Margin = new Thickness(0, 10, 0, 0) };
    readonly Button primary, secondary;
    Button? uninstallLink;
    bool finished;

    public SetupWindow(bool uninstall)
    {
        uninstallMode = uninstall;
        Title = uninstall ? "Uninstall CLAUDIO" : "CLAUDIO Setup";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = B("#1B1B1B");
        Foreground = B("#EEEEEE");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12.5;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 110, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Vinyl.ico")); } catch { }

        status.Foreground = B("#8A8A8A");
        primary = new Button { Style = (Style)FindResource("Accent"), MinWidth = 110 };
        secondary = new Button { Style = (Style)FindResource("Plain"), MinWidth = 90, Content = "Cancel", Margin = new Thickness(0, 0, 8, 0) };
        primary.Click += async (_, _) => await RunAsync();
        secondary.Click += (_, _) => Close();

        var root = new StackPanel();
        root.Children.Add(Header());

        var body = new StackPanel { Margin = new Thickness(26, 6, 26, 22) };
        if (uninstall)
        {
            body.Children.Add(Text("This removes CLAUDIO, its Start menu and desktop icons, its file types and its entry in Settings > Apps."));
            body.Children.Add(removeDataBox);
            primary.Content = "Uninstall";
        }
        else
        {
            bool update = Installer.IsInstalled;
            body.Children.Add(Text(update
                ? $"CLAUDIO is already installed. This updates it to version {Installer.Version}. Your playlist and settings are kept."
                : "Installs CLAUDIO for your Windows user. No administrator rights needed."));
            var folder = Text("Install folder:  " + Installer.InstallDir, 11);
            folder.Foreground = B("#8A8A8A");
            folder.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(folder);
            desktopBox.IsChecked = !update || Installer.HasDesktopShortcut;
            body.Children.Add(desktopBox);
            body.Children.Add(launchBox);
            primary.Content = update ? "Update" : "Install";
        }
        body.Children.Add(status);

        var buttons = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
        if (!uninstall && Installer.IsInstalled)
        {
            uninstallLink = new Button { Style = (Style)FindResource("Link"), Content = "Uninstall…" };
            uninstallLink.Click += (_, _) =>
            {
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "/uninstall") { UseShellExecute = false });
                Close();
            };
            DockPanel.SetDock(uninstallLink, Dock.Left);
            buttons.Children.Add(uninstallLink);
        }
        DockPanel.SetDock(primary, Dock.Right);
        DockPanel.SetDock(secondary, Dock.Right);
        buttons.Children.Add(primary);
        buttons.Children.Add(secondary);
        body.Children.Add(buttons);
        root.Children.Add(body);

        Content = new Border { BorderBrush = B("#2A2A2A"), BorderThickness = new Thickness(1), Child = root };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    UIElement Header()
    {
        var g = new Grid { Height = 110, Background = B("#111111") };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26, 0, 0, 0) };
        var img = new Image { Width = 56, Height = 56, Margin = new Thickness(0, 0, 16, 0) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        try
        {
            var dec = BitmapDecoder.Create(new Uri("pack://application:,,,/Vinyl.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            img.Source = dec.Frames.OrderByDescending(f => f.PixelWidth).First();
        }
        catch { }
        row.Children.Add(img);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "CLAUDIO", FontSize = 26, FontWeight = FontWeights.SemiBold });
        titles.Children.Add(new TextBlock { Text = (uninstallMode ? "Uninstall" : "Setup") + $"  ·  version {Installer.Version}", Foreground = B("#8A8A8A") });
        row.Children.Add(titles);
        g.Children.Add(row);
        var close = new Button { Style = (Style)FindResource("Close"), Content = "", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => Close();
        g.Children.Add(close);
        return g;
    }

    async Task RunAsync()
    {
        if (finished) { Close(); return; }
        primary.IsEnabled = secondary.IsEnabled = false;
        if (uninstallLink != null) uninstallLink.IsEnabled = false;
        status.Foreground = B("#8A8A8A");
        try
        {
            if (uninstallMode)
            {
                bool removeData = removeDataBox.IsChecked == true;
                status.Text = "Removing CLAUDIO…";
                await Task.Run(() => Installer.Uninstall(removeData));
                status.Text = "CLAUDIO has been removed.";
            }
            else
            {
                bool desktop = desktopBox.IsChecked == true;
                await Task.Run(() => Installer.Install(desktop, s => Dispatcher.Invoke(() => status.Text = s)));
                status.Text = "CLAUDIO is installed. You'll find it in the Start menu" + (desktop ? " and on your desktop." : ".");
                if (launchBox.IsChecked == true)
                    Process.Start(new ProcessStartInfo(Installer.AppExe) { UseShellExecute = true, WorkingDirectory = Installer.InstallDir });
            }
            status.Foreground = B("#7BD36A");
            finished = true;
            primary.Content = "Close";
            primary.IsEnabled = true;
        }
        catch (Exception ex)
        {
            status.Foreground = B("#FF5247");
            status.Text = "Something went wrong: " + ex.Message;
            primary.IsEnabled = secondary.IsEnabled = true;
        }
    }

    static TextBlock Text(string s, double size = 12.5) => new() { Text = s, TextWrapping = TextWrapping.Wrap, FontSize = size };
    static SolidColorBrush B(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
}

static class Styles
{
    const string Xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style x:Key="Plain" TargetType="Button">
    <Setter Property="Foreground" Value="#EEEEEE"/>
    <Setter Property="Background" Value="#2C2C2C"/>
    <Setter Property="Padding" Value="16,7"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <Border x:Name="Bd" Background="{TemplateBinding Background}" CornerRadius="3">
            <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="0.85"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="Bd" Property="Opacity" Value="0.7"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Bd" Property="Opacity" Value="0.4"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key="Accent" TargetType="Button" BasedOn="{StaticResource Plain}">
    <Setter Property="Background" Value="#E53935"/>
    <Setter Property="Foreground" Value="White"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
  </Style>
  <Style x:Key="Link" TargetType="Button">
    <Setter Property="Foreground" Value="#8A8A8A"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <TextBlock x:Name="T" Text="{TemplateBinding Content}" VerticalAlignment="Center" Background="Transparent"/>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="T" Property="Foreground" Value="#FF5247"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key="Close" TargetType="Button">
    <Setter Property="Width" Value="46"/>
    <Setter Property="Height" Value="32"/>
    <Setter Property="FontFamily" Value="Segoe MDL2 Assets"/>
    <Setter Property="FontSize" Value="10"/>
    <Setter Property="Foreground" Value="#CCCCCC"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <Border x:Name="Bd" Background="Transparent">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Bd" Property="Background" Value="#E81123"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType="CheckBox">
    <Setter Property="Foreground" Value="#EEEEEE"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="CheckBox">
          <StackPanel Orientation="Horizontal" Background="Transparent">
            <Border x:Name="Box" Width="16" Height="16" CornerRadius="3" BorderThickness="1" BorderBrush="#555" Background="#111111" VerticalAlignment="Center">
              <Path x:Name="Mark" Data="M3,8 L6.5,11.5 L13,4.5" Stroke="White" StrokeThickness="1.8" Visibility="Collapsed"/>
            </Border>
            <ContentPresenter Margin="9,0,0,0" VerticalAlignment="Center"/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="Mark" Property="Visibility" Value="Visible"/>
              <Setter TargetName="Box" Property="Background" Value="#E53935"/>
              <Setter TargetName="Box" Property="BorderBrush" Value="#E53935"/>
            </Trigger>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="#888"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>
""";

    public static ResourceDictionary Load() => (ResourceDictionary)XamlReader.Parse(Xaml);
}
