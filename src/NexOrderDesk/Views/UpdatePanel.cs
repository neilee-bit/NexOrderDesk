using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.2 the software update in ONE card inside the main window (the app's own day / night look, over a blurred picture of the app):
/// what's new → Update now → the download bar in the same card → Install now. No second window opens.
/// </summary>
public sealed class UpdatePanel
{
    /// <summary>For the self-test: the panel now on screen.</summary>
    internal static UpdatePanel? Current { get; private set; }

    private readonly Window _owner;
    private readonly Grid _root, _layer = new() { Focusable = true };
    private readonly StackPanel _body = new();
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly DockPanel _foot = new() { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false };
    private readonly TaskCompletionSource<string> _tcs = new();
    private UpdateCheckResult? _result;
    private string? _verifiedMsi;
    private CancellationTokenSource? _cts;
    private bool _busy, _installWarned, _closed;
    private ProgressBar? _bar;
    private TextBlock? _barText, _barTitle, _warn;

    /// <summary>For the self-test: what the card is showing (checking · message · available · downloading · ready).</summary>
    internal string State { get; private set; } = "";
    internal FrameworkElement Layer => _layer;

    private UpdatePanel(Window owner, Grid root) { _owner = owner; _root = root; }

    /// <summary>Opens the panel. With a result it shows it straight away, otherwise it checks now.
    /// Returns "later", "skip", "install" or "" (closed).</summary>
    public static Task<string> ShowAsync(Window? owner, UpdateCheckResult? preloaded = null)
    {
        owner ??= Application.Current?.MainWindow;
        if (owner?.Content is not Grid root || !owner.IsLoaded) return Task.FromResult("");
        if (Current is { } open) { open._layer.Focus(); return open._tcs.Task; }
        var p = new UpdatePanel(owner, root);
        p.Build();
        Current = p;
        if (preloaded != null) p.ShowResult(preloaded); else _ = p.CheckAsync();
        return p._tcs.Task;
    }

    /// <summary>The old entry point (menus, Profile → About): opens the same panel.</summary>
    public static void Open(UpdateCheckResult? preloaded = null) => _ = ShowAsync(null, preloaded);

    // ------------------------------------------------------------------ the layer and the card
    private void Build()
    {
        double w = Math.Max(1, _root.ActualWidth), h = Math.Max(1, _root.ActualHeight);
        Grid.SetRowSpan(_layer, Math.Max(1, _root.RowDefinitions.Count));
        Grid.SetColumnSpan(_layer, Math.Max(1, _root.ColumnDefinitions.Count));
        Panel.SetZIndex(_layer, 950);
        KeyboardNavigation.SetTabNavigation(_layer, KeyboardNavigationMode.Cycle);
        try
        {
            const double scale = 0.25;
            var shot = new RenderTargetBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            shot.Render(_root); shot.Freeze();
            var img = new Image { Source = shot, Stretch = Stretch.Fill, Margin = new Thickness(-24) };
            if (!LiteMode.On) img.Effect = new BlurEffect { Radius = 9, RenderingBias = RenderingBias.Performance };
            _layer.Children.Add(img);
        }
        catch { }
        var shade = new Border(); shade.SetResourceReference(Border.BackgroundProperty, "ShellShade");
        _layer.Children.Add(shade);

        var card = new Border { Width = 540, CornerRadius = new CornerRadius(16), Padding = new Thickness(26, 22, 26, 20), BorderThickness = new Thickness(1),
                                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxHeight = Math.Max(420, h - 80) };
        card.SetResourceReference(Border.BackgroundProperty, "ShellPanel");
        card.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        if (!LiteMode.On) card.Effect = new DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Opacity = 0.28, Direction = 270 };
        var dock = new DockPanel();
        DockPanel.SetDock(_foot, Dock.Bottom);
        DockPanel.SetDock(_buttons, Dock.Right);
        _foot.Children.Add(_buttons);
        dock.Children.Add(_foot);
        dock.Children.Add(_body);
        card.Child = dock;
        _layer.Children.Add(card);
        _layer.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_busy) { Finish(_result?.State == UpdateState.Available ? "later" : ""); e.Handled = true; } };
        _owner.Closed += (_, _) => _tcs.TrySetResult("");
        _root.Children.Add(_layer);
        _layer.Opacity = 0;
        _layer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Motion.Off ? 1 : 180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _layer.Dispatcher.BeginInvoke(() => _layer.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Finish(string key)
    {
        if (_closed) return;
        _closed = true;
        _cts?.Cancel();
        Current = null;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Motion.Off ? 1 : 140));
        fade.Completed += (_, _) => _root.Children.Remove(_layer);
        _layer.BeginAnimation(UIElement.OpacityProperty, fade);
        _tcs.TrySetResult(key);
    }

    // ------------------------------------------------------------------ small builders
    private static TextBlock T(string text, double size, string brush, FontWeight? weight = null, bool wrap = true)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private Button Btn(string text, bool main, Action click, string? icon = null)
    {
        var b = new Button { Content = text, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 7, 16, 7) };
        b.SetResourceReference(FrameworkElement.StyleProperty, main ? "BrandButton" : "ShellButton");
        if (icon != null) Ui.SetIcon(b, icon);
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        if (main) b.IsDefault = true;
        return b;
    }

    private void Buttons(params Button[] buttons)
    {
        _buttons.Children.Clear();
        foreach (var b in buttons) _buttons.Children.Add(b);
        var main = buttons.FirstOrDefault(b => b.IsDefault) ?? buttons.LastOrDefault();
        _layer.Dispatcher.BeginInvoke(() => main?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void FootLink(string? text, Action? click)
    {
        foreach (var old in _foot.Children.OfType<FrameworkElement>().Where(b => b.Tag as string == "link").ToList()) _foot.Children.Remove(old);
        if (text == null || click == null) return;
        var l = new Button { Content = text, Tag = "link", VerticalAlignment = VerticalAlignment.Center };
        l.SetResourceReference(FrameworkElement.StyleProperty, "LinkButton");
        l.Click += (_, _) => click();
        DockPanel.SetDock(l, Dock.Left);
        _foot.Children.Insert(0, l);
    }

    private void Head(string glyph, string title, string sub, string badgeBrush = "BrandTint", string iconBrush = "BrandText")
    {
        _body.Children.Clear();
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var badge = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        badge.SetResourceReference(Border.BackgroundProperty, badgeBrush);
        var ic = new TextBlock { Text = glyph, FontFamily = Ui.IconFont, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ic.SetResourceReference(TextBlock.ForegroundProperty, iconBrush);
        badge.Child = ic;
        DockPanel.SetDock(badge, Dock.Left);
        row.Children.Add(badge);
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        st.Children.Add(T(title, 19, "ShellText", FontWeights.SemiBold));
        if (sub.Length > 0) { var s = T(sub, 12, "ShellMuted"); s.Margin = new Thickness(0, 3, 0, 0); st.Children.Add(s); }
        row.Children.Add(st);
        _body.Children.Add(row);
    }

    // ------------------------------------------------------------------ states
    private async Task CheckAsync()
    {
        State = "checking";
        Head("\uE895", "Checking for updates…", $"Installed: version {AppInfo.Version}");
        _body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 6, 0, 0) });
        FootLink(null, null);
        Buttons(Btn("Close", false, () => Finish("")));
        try { ShowResult(await UpdateService.CheckAsync()); }
        catch (UpdateException ex) { Error(ex.Message); }
        catch (Exception ex) { Error("Unexpected problem: " + ex.Message); }
    }

    private void Message(string glyph, string brush, string title, string text, params Button[] extra)
    {
        State = "message";
        Head(glyph, title, "", brush == "ShellGreen" ? "ShellGreenTint" : "ShellAmberTint", brush);
        var t = T(text, 12.5, "ShellMuted"); t.LineHeight = 19;
        _body.Children.Add(t);
        FootLink(null, null);
        // the setting that was in the old update window
        var auto = new CheckBox { Content = "Check for updates automatically", Tag = "link", VerticalAlignment = VerticalAlignment.Center, IsChecked = SettingsService.Instance.AutoCheckUpdates, FontSize = 11.5 };
        auto.SetResourceReference(Control.ForegroundProperty, "ShellMuted");
        auto.Click += (_, _) => { SettingsService.Instance.AutoCheckUpdates = auto.IsChecked == true; SettingsService.Instance.Save(); };
        DockPanel.SetDock(auto, Dock.Left);
        _foot.Children.Insert(0, auto);
        Buttons(extra.Concat(new[] { Btn("Close", extra.Length == 0, () => Finish("")) }).ToArray());
    }

    private void Error(string text) =>
        Message("\uE7BA", "ShellAmber", "Update check failed", text + "\n\nPromoSys keeps working normally without the internet.", Btn("Try again", true, () => _ = CheckAsync()));

    internal void ShowResult(UpdateCheckResult r)
    {
        _result = r;
        switch (r.State)
        {
            case UpdateState.UpToDate:
                Message("\uE73E", "ShellGreen", "You are using the latest version",
                        $"{AppInfo.Title} {AppInfo.Version}" + (r.Manifest is { ReleaseDate.Length: > 0 } m0 ? $"  ·  latest release {m0.Version}, {m0.ReleaseDate}" : ""));
                break;
            case UpdateState.NotConfigured:
                Message("\uE946", "ShellAmber", "Online updates are not set up", r.Message);
                break;
            case UpdateState.TooOld:
                Message("\uE7BA", "ShellAmber", $"Version {r.Manifest?.Version} needs a manual install", r.Message, Btn("Release page", false, OpenReleasePage));
                break;
            case UpdateState.Available when r.Manifest != null:
                ShowAvailable(r.Manifest);
                break;
        }
    }

    private void ShowAvailable(UpdateManifest m)
    {
        State = "available";
        Head("\uE896", $"PromoSys {m.Version} is ready", $"Installed {AppInfo.Version}  →  new {m.Version}" + (m.ReleaseDate.Length > 0 ? $"  ·  {m.ReleaseDate}" : ""));
        var whatsNew = T("WHAT'S NEW", 10.5, "ShellFaint", FontWeights.Bold); whatsNew.Margin = new Thickness(0, 2, 0, 6);
        _body.Children.Add(whatsNew);
        var notes = new StackPanel();
        foreach (var (text, heading) in NoteLines(m.ReleaseNotes))
        {
            if (heading) { var hd = T(text, 13, "ShellText", FontWeights.SemiBold); hd.Margin = new Thickness(0, notes.Children.Count == 0 ? 0 : 10, 0, 3); notes.Children.Add(hd); continue; }
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Margin = new Thickness(2, 7, 9, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Brand");
            DockPanel.SetDock(dot, Dock.Left); row.Children.Add(dot);
            var tb = T(text, 12, "ShellMuted"); tb.LineHeight = 18; row.Children.Add(tb);
            notes.Children.Add(row);
        }
        if (notes.Children.Count == 0) notes.Children.Add(T("No release notes.", 12, "ShellFaint"));
        var box = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 10, 10) };
        box.SetResourceReference(Border.BackgroundProperty, "ShellCard"); box.SetResourceReference(Border.BorderBrushProperty, "ShellLineSoft");
        box.Child = new ScrollViewer { Content = notes, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _body.Children.Add(box);
        // the download bar lives in the same card (hidden until "Update now")
        _barTitle = T("", 12.5, "ShellText", FontWeights.SemiBold); _barTitle.Margin = new Thickness(0, 14, 0, 6); _barTitle.Visibility = Visibility.Collapsed;
        _bar = new ProgressBar { Height = 6, Maximum = 100, Visibility = Visibility.Collapsed };
        _bar.SetResourceReference(Control.ForegroundProperty, "Brand");
        _barText = T("", 11, "ShellMuted"); _barText.Margin = new Thickness(0, 5, 0, 0); _barText.Visibility = Visibility.Collapsed;
        _warn = T("", 11.5, "ShellAmber", FontWeights.SemiBold); _warn.Margin = new Thickness(0, 10, 0, 0); _warn.Visibility = Visibility.Collapsed;
        _body.Children.Add(_barTitle); _body.Children.Add(_bar); _body.Children.Add(_barText); _body.Children.Add(_warn);
        FootLink("Skip this version", () => { SettingsService.Instance.SkippedVersion = m.Version; SettingsService.Instance.Save(); Finish("skip"); });
        Buttons(Btn("Later", false, () => Finish("later")), Btn("Update now", true, () => _ = DownloadAsync(m), "\uE896"));
    }

    /// <summary>Release notes (Markdown) as headings and points.</summary>
    internal static List<(string Text, bool Heading)> NoteLines(string? md)
    {
        var list = new List<(string, bool)>();
        foreach (var raw in (md ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var l = raw.Trim();
            if (l.Length == 0) continue;
            bool heading = Regex.IsMatch(l, @"^#{1,6}\s") || Regex.IsMatch(l, @"^\*\*[^*]+\*\*$");
            l = Regex.Replace(l, @"^#{1,6}\s*", "");
            l = Regex.Replace(l, @"^[-*]\s+", "");
            l = l.Replace("**", "").Replace("__", "").Replace("`", "").Trim();
            if (l.Length == 0) continue;
            if (heading && l.StartsWith("PromoSys", StringComparison.OrdinalIgnoreCase) && list.Count == 0) continue;   // the title is in the card head
            list.Add((l, heading));
        }
        return list;
    }

    // ------------------------------------------------------------------ download (in the same card)
    private async Task DownloadAsync(UpdateManifest m)
    {
        if (_busy || _bar == null || _barText == null || _barTitle == null) return;
        _busy = true;
        State = "downloading";
        _cts = new CancellationTokenSource();
        _barTitle.Text = $"Downloading version {m.Version}…"; _barTitle.Visibility = _bar.Visibility = _barText.Visibility = Visibility.Visible;
        _bar.IsIndeterminate = false; _bar.Value = 0; _barText.Text = "Starting…";
        FootLink(null, null);
        Buttons(Btn("Cancel", false, () => _cts?.Cancel()));
        var progress = new Progress<(long done, long total)>(p =>
        {
            if (p.total > 0) { _bar.Value = Math.Min(100, p.done * 100.0 / p.total); _barText.Text = $"{p.done / 1048576.0:0.0} of {p.total / 1048576.0:0.0} MB  ·  {_bar.Value:0}%"; }
            else { _bar.IsIndeterminate = true; _barText.Text = $"{p.done / 1048576.0:0.0} MB"; }
        });
        try
        {
            _verifiedMsi = await UpdateService.DownloadAsync(m, progress, _cts.Token);
            Ready(m);
        }
        catch (OperationCanceledException) { if (!_closed) ShowAvailable(m); }
        catch (UpdateException ex) { if (!_closed) Error(ex.Message); }
        catch (Exception ex) { if (!_closed) Error("The download failed: " + ex.Message); }
        finally { _busy = false; }
    }

    /// <summary>Downloaded and checked: Install now.</summary>
    internal void Ready(UpdateManifest m)
    {
        State = "ready";
        if (_bar == null || _barText == null || _barTitle == null) ShowAvailable(m);
        _bar!.IsIndeterminate = false; _bar.Value = 100;
        _barTitle!.Text = $"Version {m.Version} is downloaded and checked";
        _barTitle.Visibility = _bar.Visibility = _barText!.Visibility = Visibility.Visible;
        _barText.Text = "Install now: PromoSys closes, updates and opens again by itself (about a minute).";
        Buttons(Btn("Later", false, () => Finish("later")), Btn("Install now", true, Install, "\uE8FB"));
    }

    // ------------------------------------------------------------------ install
    private void Install()
    {
        if (_verifiedMsi == null || _warn == null) return;
        if (UpdateService.InstallerBusy()) { Warn("Another installation is running on this PC. Wait until it has finished, then click Install now again."); return; }
        int others = UpdateService.OtherInstances();
        if (others > 0) { Warn($"PromoSys is open {others} more time(s). Close the other window(s) first, then click Install now again."); return; }
        int open = (_owner.DataContext as MainViewModel)?.Tabs.Count(t => t.IsEditable) ?? 0;
        if (open > 0 && !_installWarned)
        {
            _installWarned = true;
            Warn($"{open} open order(s) are not submitted and will be closed. Submit them first, or click Install anyway.");
            if (_buttons.Children.OfType<Button>().LastOrDefault() is { } b) b.Content = "Install anyway";
            return;
        }
        try
        {
            SettingsService.Instance.Save();
            UpdateService.StartInstall(_verifiedMsi);
        }
        catch (Exception ex) { Error(ex.Message); return; }
        _tcs.TrySetResult("install");
        App.Exiting = true;
        Application.Current.Shutdown();
    }

    private void Warn(string text) { if (_warn == null) return; _warn.Text = text; _warn.Visibility = Visibility.Visible; }

    private void OpenReleasePage()
    {
        var url = _result?.Manifest?.ReleasePage is { Length: > 0 } p && p.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ? p : UpdateService.ReleasesPage;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
