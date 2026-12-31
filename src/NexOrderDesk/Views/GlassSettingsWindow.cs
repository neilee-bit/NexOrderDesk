using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>
/// 1.0.5 My profile → Appearance → Liquid glass → Customize: the six looks at the top (a click switches the whole app at
/// once), presets, each look's own settings (only the ones that matter for that look), appearance, the rendering profile,
/// and a live preview that redraws as a slider moves. Apply changes puts the settings on the whole app; Reset current
/// look / Restore default settings / Save custom preset do what they say.
/// </summary>
public sealed class GlassSettingsWindow : Window
{
    private GlassConfig _cfg;
    private bool _dirty, _building;
    private readonly GlassModePicker _picker = new(compact: false);
    private readonly StackPanel _sliders = new();
    private readonly WrapPanel _presets = new();
    private readonly Border _preview = new() { CornerRadius = new CornerRadius(14), ClipToBounds = true };
    private readonly Button _apply;
    private readonly TextBlock _status = new(), _qualityNote = new(), _modeTitle = new();
    private readonly CheckBox _onBox = new(), _reduceGlass = new(), _reduceMotion = new();
    private readonly Dictionary<GlassAppearance, RadioButton> _appearance = new();
    private readonly Dictionary<GlassQuality, RadioButton> _quality = new();
    private readonly DispatcherTimer _redraw;
    private readonly Dictionary<string, (Slider Slider, TextBlock Value)> _rows = new();

    /// <summary>For the self-test.</summary>
    internal GlassConfig Working => _cfg;
    internal bool Dirty => _dirty;
    internal FrameworkElement PreviewRoot => _preview;
    internal GlassModePicker Picker => _picker;
    internal IReadOnlyCollection<string> ShownSettings => _rows.Keys;
    internal bool AskOnClose { get; set; } = true;
    internal Func<Window?, string, string?> AskName { get; set; } =
        (owner, initial) => PromptWindow.Ask(owner, "Save custom preset", "A name for these glass settings:", initial);

    public GlassSettingsWindow()
    {
        _cfg = ShellTheme.GlassCfg.Copy();
        Title = "Liquid glass";
        Width = 1120; Height = 780; MinWidth = 900; MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; ResizeMode = ResizeMode.CanResizeWithGrip;
        FontFamily = new FontFamily("Segoe UI"); UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "ShellPanel");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        _redraw = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(90) };
        _redraw.Tick += (_, _) => { _redraw.Stop(); DrawPreview(); };

        var root = new DockPanel();
        root.SetResourceReference(Panel.BackgroundProperty, "ShellPanel");

        // ---- head: title, what it is, the on / off switch
        var head = new DockPanel { Margin = new Thickness(22, 16, 22, 10) };
        DockPanel.SetDock(head, Dock.Top);
        _onBox.SetResourceReference(StyleProperty, "ToggleSwitch");
        _onBox.IsChecked = ShellTheme.Glass;
        _onBox.Click += (_, _) => TurnOn(_onBox.IsChecked == true);
        System.Windows.Automation.AutomationProperties.SetName(_onBox, "Liquid glass");
        var onRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        onRow.Children.Add(T("Liquid glass", 12.5, "ShellMuted", FontWeights.SemiBold, new Thickness(0, 0, 10, 0)));
        onRow.Children.Add(_onBox);
        DockPanel.SetDock(onRow, Dock.Right);
        head.Children.Add(onRow);
        var titles = new StackPanel();
        titles.Children.Add(T("Liquid glass", 19, "ShellText", FontWeights.SemiBold));
        titles.Children.Add(T("Pick a look - the whole app changes at once. Each look keeps its own settings; Apply changes puts your adjustments on the app.", 12, "ShellMuted", null, new Thickness(0, 2, 0, 0)));
        head.Children.Add(titles);
        root.Children.Add(head);

        // ---- the looks
        _picker.Margin = new Thickness(22, 4, 14, 4);
        _picker.ModeChosen += ChooseMode;
        DockPanel.SetDock(_picker, Dock.Top);
        root.Children.Add(_picker);

        // ---- foot: buttons
        var foot = new DockPanel { Margin = new Thickness(22, 10, 22, 16) };
        DockPanel.SetDock(foot, Dock.Bottom);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(right, Dock.Right);
        right.Children.Add(Btn("Restore default settings", "ShellButton", RestoreDefaults, "\uE777", "Every look back to its starting settings (your saved presets stay)"));
        right.Children.Add(Btn("Reset current look", "ShellButton", ResetMode, "\uE72C", "This look back to its starting settings"));
        right.Children.Add(Btn("Save custom preset", "ShellButton", SavePreset, "\uE74E", "Keep this look and its settings under a name"));
        _apply = Btn("Apply changes", "BrandButton", ApplyChanges, "\uE73E", "Put these settings on the whole app");
        right.Children.Add(_apply);
        var close = Btn("Close", "ShellButton", Close, null, null); close.IsCancel = true;
        right.Children.Add(close);
        foot.Children.Add(right);
        _status.FontSize = 11.5; _status.TextWrapping = TextWrapping.Wrap; _status.VerticalAlignment = VerticalAlignment.Center;
        _status.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        foot.Children.Add(_status);
        root.Children.Add(foot);

        // ---- body: settings (left) and the live preview (right)
        var body = new Grid { Margin = new Thickness(22, 6, 22, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new StackPanel { Margin = new Thickness(0, 0, 14, 12) };
        _modeTitle.FontSize = 13; _modeTitle.FontWeight = FontWeights.SemiBold; _modeTitle.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        left.Children.Add(_modeTitle);

        left.Children.Add(Header("APPEARANCE"));
        left.Children.Add(Seg(new[] { (GlassAppearance.Dark, "Dark"), (GlassAppearance.Light, "Light"), (GlassAppearance.Follow, "Follow app theme") }, _appearance,
                              a => { _cfg.Appearance = a; Changed(); }));

        left.Children.Add(Header("PRESETS"));
        _presets.Margin = new Thickness(0, 2, 0, 0);
        left.Children.Add(_presets);

        left.Children.Add(_sliders);

        left.Children.Add(Header("PERFORMANCE"));
        left.Children.Add(Seg(new[] { (GlassQuality.Auto, "Auto"), (GlassQuality.Quality, "Quality"), (GlassQuality.Performance, "Performance") }, _quality,
                              q => { _cfg.Quality = q; Changed(); }));
        _qualityNote.FontSize = 11; _qualityNote.TextWrapping = TextWrapping.Wrap; _qualityNote.Margin = new Thickness(0, 5, 0, 0);
        _qualityNote.SetResourceReference(TextBlock.ForegroundProperty, "ShellFaint");
        left.Children.Add(_qualityNote);
        left.Children.Add(Switch(_reduceGlass, "Reduce transparency", "Nearly solid panes - easiest to read", v => { _cfg.ReduceTransparency = v; Changed(); }));
        left.Children.Add(Switch(_reduceMotion, "Reduce animation", "Change looks without the fade", v => { _cfg.ReduceMotion = v; Changed(); }));

        var scroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        body.Children.Add(scroll);

        var previewHost = new DockPanel();
        var ph = T("LIVE PREVIEW", 10.5, "ShellFaint", FontWeights.Bold, new Thickness(2, 0, 0, 6));
        DockPanel.SetDock(ph, Dock.Top);
        previewHost.Children.Add(ph);
        _preview.Child = BuildPreview();
        _preview.Margin = new Thickness(0, 0, 0, 12);
        previewHost.Children.Add(_preview);
        Grid.SetColumn(previewHost, 1);
        body.Children.Add(previewHost);
        root.Children.Add(body);

        Content = root;
        WindowFrame.Attach(this);
        Closing += (_, e) =>
        {
            if (!_dirty || !AskOnClose) return;
            var r = MessageBox.Show(this, "Apply your glass changes before closing?", "Liquid glass", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) e.Cancel = true;
            else if (r == MessageBoxResult.Yes) ApplyChanges();
        };
        ShellTheme.Changed += OnTheme;
        Closed += (_, _) => ShellTheme.Changed -= OnTheme;
        Refresh();
    }

    public static void Open(Window? owner)
    {
        var w = new GlassSettingsWindow();
        if (owner is { IsLoaded: true }) w.Owner = owner;
        w.ShowDialog();
    }

    private void OnTheme() { if (!_building) { _picker.Refresh(_cfg, Dark); } }

    private bool Dark => ShellTheme.EffectiveDark(ShellTheme.AppDark, true, _cfg);

    // ================================================================ actions
    private void TurnOn(bool on)
    {
        UiPrefs.Instance.LiquidGlass = on; UiPrefs.Instance.Save();
        GlassFade.Run(() => ShellTheme.SetGlass(on));
        _onBox.IsChecked = on;
        Status(on ? "Liquid glass is on." : "Liquid glass is off - the usual solid look.");
    }

    /// <summary>A look picked: the whole app switches to it at once (and Liquid glass comes on if it was off).</summary>
    internal void ChooseMode(GlassMode m)
    {
        _cfg.Mode = m;
        Commit($"{GlassStyle.Info(m).Name} is on.");
        if (!ShellTheme.Glass) TurnOn(true);
        Refresh();
    }

    internal void UsePreset(GlassPreset p)
    {
        _cfg.Mode = p.Mode;
        _cfg.Set(p.Mode, p.Params);
        Commit($"Preset \"{p.Name}\" ({GlassStyle.Info(p.Mode).Name}) is on.");
        if (!ShellTheme.Glass) TurnOn(true);
        Refresh();
    }

    internal void ApplyChanges()
    {
        Commit(ShellTheme.Glass ? "Changes applied to the whole app." : "Changes saved - they show when Liquid glass is on.");
    }

    private void Commit(string message)
    {
        var cfg = _cfg.Copy();
        GlassFade.Run(() => ShellTheme.SetGlassConfig(cfg));
        _dirty = false;
        UpdateApply();
        Status(message);
    }

    internal void ResetMode()
    {
        _cfg.Set(_cfg.Mode, GlassStyle.Defaults(_cfg.Mode));
        Changed(rebuild: true);
        Status($"{GlassStyle.Info(_cfg.Mode).Name} is back to its starting settings - Apply changes to use them.");
    }

    internal void RestoreDefaults()
    {
        var keep = _cfg.Custom;
        _cfg = new GlassConfig { Custom = keep };
        Changed(rebuild: true);
        Status("Every look is back to its starting settings (Midnight Crystal, dark) - Apply changes to use them. Your presets are kept.");
    }

    internal void SavePreset()
    {
        var name = AskName(this, GlassStyle.Info(_cfg.Mode).Name + " (mine)")?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (name.Length > 40) name = name[..40];
        _cfg.Custom.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _cfg.Custom.Add(new GlassPreset { Name = name, Mode = _cfg.Mode, Params = _cfg.For(_cfg.Mode).Copy() });
        KeepPresets();
        RenderPresets();
        Status($"Saved \"{name}\".");
    }

    private void DeletePreset(GlassPreset p)
    {
        if (AskOnClose && MessageBox.Show(this, $"Delete the preset \"{p.Name}\"?", "Liquid glass", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _cfg.Custom.RemoveAll(x => x.Name == p.Name);
        KeepPresets();
        RenderPresets();
        Status($"Deleted \"{p.Name}\".");
    }

    /// <summary>Saved presets are kept straight away, without applying other unapplied changes.</summary>
    private void KeepPresets()
    {
        var applied = ShellTheme.GlassCfg.Copy();
        applied.Custom = _cfg.Copy().Custom;
        ShellTheme.SetGlassConfig(applied);
    }

    /// <summary>A setting moved: the preview redraws (shortly, so dragging stays smooth); Apply changes puts it on the app.</summary>
    internal void SetValue(string key, int value)
    {
        if (_rows.TryGetValue(key, out var row)) row.Slider.Value = value;
        else { GlassStyle.ControlOf(key).Set(_cfg.For(_cfg.Mode), value); Changed(); }
    }

    private void Changed(bool rebuild = false)
    {
        if (_building) return;
        _dirty = !SameAsApplied();
        UpdateApply();
        if (rebuild) Refresh(); else _redraw.Start();
    }

    private bool SameAsApplied()
    {
        var a = ShellTheme.GlassCfg;
        return a.Mode == _cfg.Mode && a.Appearance == _cfg.Appearance && a.Quality == _cfg.Quality && a.ReduceTransparency == _cfg.ReduceTransparency
               && a.ReduceMotion == _cfg.ReduceMotion && GlassStyle.Modes.All(m => a.For(m.Mode).SameAs(_cfg.For(m.Mode)));
    }

    private void UpdateApply() { _apply.IsEnabled = _dirty; }
    private void Status(string s) => _status.Text = s;

    // ================================================================ showing the state
    private void Refresh()
    {
        _building = true;
        try
        {
            _picker.Refresh(_cfg, Dark);
            var info = GlassStyle.Info(_cfg.Mode);
            _modeTitle.Text = $"{info.Name} settings";
            foreach (var (a, rb) in _appearance) rb.IsChecked = a == _cfg.Appearance;
            foreach (var (q, rb) in _quality) rb.IsChecked = q == _cfg.Quality;
            _qualityNote.Text = (GlassRenderer.UseQuality(_cfg.Quality) ? "Quality: a real soft blur and frost grain behind the glass, drawn once and kept." :
                                 "Performance: light drawings only - best for older PCs.")
                                + (_cfg.Quality == GlassQuality.Auto ? (GlassRenderer.UseQuality(GlassQuality.Auto) ? " Auto picked Quality for this PC." : " Auto picked Performance for this PC.") : "");
            _reduceGlass.IsChecked = _cfg.ReduceTransparency;
            _reduceMotion.IsChecked = _cfg.ReduceMotion;
            RenderPresets();
            RenderSliders();
        }
        finally { _building = false; }
        DrawPreview();
        UpdateApply();
    }

    private void RenderPresets()
    {
        _presets.Children.Clear();
        foreach (var p in GlassStyle.Presets.Concat(_cfg.Custom))
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            var b = Btn(p.Name, "ShellButton", () => UsePreset(p), null, $"{GlassStyle.Info(p.Mode).Name}{(p.BuiltIn ? "" : " · your preset")}");
            b.Margin = new Thickness(0, 0, p.BuiltIn ? 6 : 0, 6); b.Padding = new Thickness(10, 3, 10, 3); b.FontSize = 11.5;
            chip.Children.Add(b);
            if (!p.BuiltIn)
            {
                var x = Btn("\uE711", "ShellButton", () => DeletePreset(p), null, "Delete this preset");
                x.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"); x.FontSize = 9; x.Padding = new Thickness(6, 3, 6, 3); x.Margin = new Thickness(2, 0, 6, 6);
                System.Windows.Automation.AutomationProperties.SetName(x, "Delete " + p.Name);
                chip.Children.Add(x);
            }
            _presets.Children.Add(chip);
        }
    }

    /// <summary>Only the settings that matter for this look, in their groups.</summary>
    private void RenderSliders()
    {
        _sliders.Children.Clear(); _rows.Clear();
        var info = GlassStyle.Info(_cfg.Mode);
        var p = _cfg.For(_cfg.Mode);
        foreach (var group in GlassStyle.Controls.Where(c => info.Keys.Contains(c.Key)).GroupBy(c => c.Group))
        {
            _sliders.Children.Add(Header(group.Key.ToUpperInvariant()));
            foreach (var c in group)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 4), ToolTip = c.Hint };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
                var name = T(c.Name, 12, "ShellText"); name.VerticalAlignment = VerticalAlignment.Center;
                var value = T(c.Show(c.Get(p)), 11.5, "ShellMuted"); value.VerticalAlignment = VerticalAlignment.Center; value.TextAlignment = TextAlignment.Right;
                var slider = new Slider { Minimum = c.Min, Maximum = c.Max, Value = c.Get(p), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
                slider.SetResourceReference(StyleProperty, "GlassSlider");
                System.Windows.Automation.AutomationProperties.SetName(slider, c.Name);
                var ctl = c;
                slider.ValueChanged += (_, e) =>
                {
                    int v = (int)Math.Round(e.NewValue);
                    ctl.Set(_cfg.For(_cfg.Mode), v);
                    value.Text = ctl.Show(v);
                    Changed();
                };
                Grid.SetColumn(slider, 1); Grid.SetColumn(value, 2);
                row.Children.Add(name); row.Children.Add(slider); row.Children.Add(value);
                _sliders.Children.Add(row);
                _rows[c.Key] = (slider, value);
            }
            if (group.Key == "Lighting" && LiteMode.On)
                _sliders.Children.Add(T("Lite mode is on, so the app hides all shadows (the preview still shows them). Turn Lite mode off in My profile → Look & performance to see the glass shadow.",
                                        11, "ShellFaint", null, new Thickness(0, 0, 0, 4)));
        }
    }

    // ================================================================ the live preview
    /// <summary>Redraws the preview with the working settings (a smaller picture behind the glass, so it is quick).</summary>
    private void DrawPreview()
    {
        var size = new Size(Math.Max(320, _preview.ActualWidth > 0 ? _preview.ActualWidth * 0.6 : 420), Math.Max(220, _preview.ActualHeight > 0 ? _preview.ActualHeight * 0.6 : 300));
        var d = ShellTheme.BuildResources(Dark, true, _cfg, size);
        d["SoftShadow"] = d["GlassShadow"];
        _preview.Resources = d;
    }

    private FrameworkElement BuildPreview()
    {
        var root = new Grid();
        root.SetResourceReference(Panel.BackgroundProperty, "ShellBg");

        // background content behind the glass: coloured order cards and big text, to see what the glass does to them
        var behind = new Canvas { IsHitTestVisible = false };
        void Blob(double x, double y, double w, double h, string hex, string text)
        {
            var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                                 Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 10, 12, 10) } };
            Canvas.SetLeft(b, x); Canvas.SetTop(b, y);
            behind.Children.Add(b);
        }
        Blob(150, 70, 160, 80, "#E0B23A", "Order #1517");
        Blob(330, 40, 140, 120, "#3A7BFF", "Printing");
        Blob(240, 230, 210, 70, "#2BB39B", "Delivered today · 4");
        Blob(470, 200, 120, 150, "#D9467A", "Sewing");
        root.Children.Add(behind);

        // side bar
        var side = new Border { Width = 58, HorizontalAlignment = HorizontalAlignment.Left, BorderThickness = new Thickness(0, 0, 1, 0) };
        side.SetResourceReference(Border.BackgroundProperty, "ShellSide");
        side.SetResourceReference(Border.BorderBrushProperty, "ShellLineSoft");
        var nav = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var (glyph, on) in new[] { ("\uE80F", true), ("\uE7BF", false), ("\uE916", false), ("\uE8A5", false), ("\uE716", false) })
        {
            var item = new Border { Width = 38, Height = 34, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(1) };
            if (on) { item.SetResourceReference(Border.BackgroundProperty, "ShellSelect"); item.SetResourceReference(Border.BorderBrushProperty, "ShellLine"); }
            var ic = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ic.SetResourceReference(TextBlock.ForegroundProperty, on ? "BrandText" : "ShellMuted");
            item.Child = ic;
            nav.Children.Add(item);
        }
        side.Child = nav;
        root.Children.Add(side);

        // top bar with a search box
        var bar = new Border { Height = 46, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(58, 0, 0, 0), BorderThickness = new Thickness(0, 0, 0, 1) };
        bar.SetResourceReference(Border.BackgroundProperty, "ShellBar");
        bar.SetResourceReference(Border.BorderBrushProperty, "ShellLineSoft");
        var search = new Border { Width = 220, Height = 28, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 0, 0, 0), BorderThickness = new Thickness(1) };
        search.SetResourceReference(Border.BackgroundProperty, "ShellInput");
        search.SetResourceReference(Border.BorderBrushProperty, "ShellInputLine");
        search.Child = T("Search orders…", 11.5, "ShellFaint", null, new Thickness(10, 0, 0, 0));
        ((TextBlock)search.Child).VerticalAlignment = VerticalAlignment.Center;
        bar.Child = search;
        root.Children.Add(bar);

        // a floating glass panel with controls
        var panel = new Border
        {
            Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(96, 82, 0, 16),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 14, 16, 14)
        };
        panel.SetResourceReference(Border.BackgroundProperty, "ShellPanel");
        panel.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        panel.SetResourceReference(Border.BorderThicknessProperty, "GlassRim");
        panel.SetResourceReference(EffectProperty, "SoftShadow");
        var ps = new StackPanel();
        ps.Children.Add(T("Floating panel", 14, "ShellText", FontWeights.SemiBold));
        ps.Children.Add(T("The text stays on a calm surface.", 11.5, "ShellMuted", null, new Thickness(0, 2, 0, 10)));
        var card = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 10) };
        card.SetResourceReference(Border.BackgroundProperty, "ShellCard");
        card.SetResourceReference(Border.BorderBrushProperty, "ShellLineSoft");
        card.SetResourceReference(Border.BorderThicknessProperty, "GlassRim");
        var cardText = new StackPanel();
        cardText.Children.Add(T("Order #1516 · spiderman cap", 12, "ShellText", FontWeights.SemiBold));
        cardText.Children.Add(T("Now at Paper Printing", 11, "ShellMuted"));
        card.Child = cardText;
        ps.Children.Add(card);
        var c1 = new CheckBox { Content = "Approved", IsChecked = true, Margin = new Thickness(0, 2, 0, 4) }; c1.SetResourceReference(StyleProperty, "ShellCheck");
        var c2 = new CheckBox { Content = "Sample order", Margin = new Thickness(0, 0, 0, 6) }; c2.SetResourceReference(StyleProperty, "ShellCheck");
        ps.Children.Add(c1); ps.Children.Add(c2);
        var radios = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var r1 = new RadioButton { Content = "Front", IsChecked = true, GroupName = "glass-preview" }; r1.SetResourceReference(StyleProperty, "ShellRadio");
        var r2 = new RadioButton { Content = "Back", GroupName = "glass-preview" }; r2.SetResourceReference(StyleProperty, "ShellRadio");
        radios.Children.Add(r1); radios.Children.Add(r2);
        ps.Children.Add(radios);
        var sw = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tg = new CheckBox { IsChecked = true }; tg.SetResourceReference(StyleProperty, "ToggleSwitch");
        DockPanel.SetDock(tg, Dock.Right);
        sw.Children.Add(tg);
        sw.Children.Add(T("Notifications", 12, "ShellText"));
        ps.Children.Add(sw);
        var combo = new ComboBox { Height = 30, Margin = new Thickness(0, 0, 0, 12), ItemsSource = new[] { "Printing", "Sewing Line", "Completed" }, SelectedIndex = 0 };
        combo.SetResourceReference(StyleProperty, "ShellCombo");
        ps.Children.Add(combo);
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        var b1 = new Button { Content = "Approve" }; b1.SetResourceReference(StyleProperty, "BrandButton");
        var b2 = new Button { Content = "View", Margin = new Thickness(8, 0, 0, 0) }; b2.SetResourceReference(StyleProperty, "ShellButton");
        btns.Children.Add(b1); btns.Children.Add(b2);
        ps.Children.Add(btns);
        panel.Child = ps;
        root.Children.Add(panel);

        // a small raised glass chip (overlapping glass on glass)
        var chip = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 64, 22, 0), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10, 14, 10) };
        chip.SetResourceReference(Border.BackgroundProperty, "ShellRaised");
        chip.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
        chip.SetResourceReference(Border.BorderThicknessProperty, "GlassRim");
        chip.SetResourceReference(EffectProperty, "SoftShadow");
        var chipText = new StackPanel();
        chipText.Children.Add(T("12:15", 22, "ShellText", FontWeights.Light));
        chipText.Children.Add(T("Friday, 1 January", 11, "ShellMuted"));
        chip.Child = chipText;
        root.Children.Add(chip);
        return root;
    }

    // ================================================================ small builders
    private static TextBlock T(string text, double size, string brush, FontWeight? weight = null, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = weight ?? FontWeights.Normal, Margin = margin ?? new Thickness(0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static TextBlock Header(string text)
    {
        var t = T(text, 10.5, "ShellFaint", FontWeights.Bold, new Thickness(0, 14, 0, 6));
        return t;
    }

    private Button Btn(string text, string style, Action click, string? glyph, string? tip)
    {
        var b = new Button { Margin = new Thickness(8, 0, 0, 0), ToolTip = tip };
        b.SetResourceReference(StyleProperty, style);
        if (glyph != null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            b.Content = sp;
        }
        else b.Content = text;
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private Border Seg<T>(IEnumerable<(T Value, string Text)> items, Dictionary<T, RadioButton> map, Action<T> pick) where T : notnull
    {
        var group = new Border { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(2) };
        group.SetResourceReference(StyleProperty, "SegGroup");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var name = "glass-seg-" + typeof(T).Name + Guid.NewGuid().ToString("N")[..6];
        foreach (var (value, text) in items)
        {
            var rb = new RadioButton { Content = text, GroupName = name };
            rb.SetResourceReference(StyleProperty, "SegButton");
            var v = value;
            rb.Checked += (_, _) => { if (!_building) pick(v); };
            map[value] = rb;
            row.Children.Add(rb);
        }
        group.Child = row;
        return group;
    }

    private FrameworkElement Switch(CheckBox box, string title, string hint, Action<bool> changed)
    {
        var g = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(T(title, 12, "ShellText", FontWeights.SemiBold));
        text.Children.Add(T(hint, 11, "ShellMuted"));
        g.Children.Add(text);
        box.SetResourceReference(StyleProperty, "ToggleSwitch");
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        box.Click += (_, _) => changed(box.IsChecked == true);
        Grid.SetColumn(box, 1);
        g.Children.Add(box);
        return g;
    }
}
