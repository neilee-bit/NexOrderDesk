using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NexOrderDesk.Cloud;
using NexOrderDesk.Core;
using NexOrderDesk.Services;
namespace NexOrderDesk.Views;

/// <summary>v0.5 Admin → Quotations: letterheads (Pro / Iro) and the AI quotation assistant (v0.6: providers, models, free filter).</summary>
public partial class QuoteSettingsPanel : UserControl
{
    private const double PW = QuoteRenderer.A4W, PH = QuoteRenderer.A4H;
    private LetterheadSettings _lh = new();
    private string _editing = "pro";
    private bool _filling, _loaded;
    private Point? _dragFrom;

    public const string KnowledgeTemplate =
        "# Price list (LKR, per piece)\n" +
        "Round neck T-shirt 180 GSM cotton: 1-49 pcs 1,450 | 50-99 pcs 1,350 | 100+ pcs 1,250\n" +
        "Polo T-shirt 220 GSM: 1-49 pcs 2,150 | 50+ pcs 1,950\n" +
        "Screen print, per colour per side: 120\n" +
        "Full sublimation (polyester): add 650\n\n" +
        "# Terms\n" +
        "Delivery: 10-14 working days after the design is approved\n" +
        "Advance: 50% with the order, balance before delivery\n" +
        "Quotation valid for 14 days\n";

    public QuoteSettingsPanel()
    {
        InitializeComponent();
        foreach (var p in AgentSettings.Providers) ProviderBox.Items.Add(p.Name);
        foreach (var (key, name) in PaymentPlacement.All) PlaceBox.Items.Add(new ComboBoxItem { Content = name, Tag = key });
        IsVisibleChanged += async (_, _) => { if (IsVisible && !_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private LetterheadDef Current => _lh.Get(_editing);

    private async Task LoadAsync()
    {
        LhStatus.Text = "Loading…";
        try
        {
            await LetterheadStore.LoadAsync(force: true);
            _lh = JsonSerializer.Deserialize<LetterheadSettings>(JsonSerializer.Serialize(LetterheadStore.Settings)) ?? new();
            if (_lh.Pro.Name.Length == 0) _lh.Pro.Name = "Pro";
            if (_lh.Iro.Name.Length == 0) _lh.Iro.Name = "Iro";
            await ShowLetterheadAsync();
            LhStatus.Text = "";
            var agent = await PromoApi.Instance.SettingAsync<AgentSettings>("quote_agent") ?? new AgentSettings();
            AgentEnabled.IsChecked = agent.Enabled;
            BaseUrlBox.Text = agent.BaseUrl;
            _enabled = agent.Models.Where(m => m.Trim().Length > 0).Distinct().ToList();
            _filling = true;
            ProviderBox.SelectedIndex = Math.Max(0, Array.FindIndex(AgentSettings.Providers, p => p.Key == agent.Provider));
            _filling = false;
            ShowProvider();
            ModelBox.Text = agent.Model;
            FillModelBox();
            KnowledgeBox.Text = agent.Knowledge.Length > 0 ? agent.Knowledge : KnowledgeTemplate;
            await ShowKeyStateAsync();
        }
        catch (CloudException ex) { LhStatus.Text = "⚠  " + ex.Message; }
    }

    private async Task ShowKeyStateAsync()
    {
        var keys = await PromoApi.Instance.ProviderKeysSetAsync();
        bool old = Provider == "custom" && await PromoApi.Instance.AgentKeySetAsync();
        var names = AgentSettings.Providers.Where(p => keys.Contains(p.Key)).Select(p => p.Name).ToList();
        KeyState.Text = (keys.Contains(Provider) || old ? $"✔  A {ProviderName} key is saved on the server (type a new one to replace it, or Save an empty box to remove it)."
                                                       : $"No {ProviderName} key saved yet.")
                        + (names.Count > 0 ? $"  Keys saved: {string.Join(", ", names)}." : "");
    }

    // ------------------------------------------------------------------ v0.6 providers + models
    public sealed class ModelItem : ObservableObject
    {
        private bool _on;
        public string Provider { get; init; } = "";
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public bool Free { get; init; }
        public string Spec => Provider + "|" + Id;
        public bool IsOn { get => _on; set { if (Set(ref _on, value)) Toggled?.Invoke(this); } }
        public event Action<ModelItem>? Toggled;
    }

    private List<ModelItem> _models = new();
    private List<string> _enabled = new();

    private string Provider => ProviderBox.SelectedIndex >= 0 ? AgentSettings.Providers[ProviderBox.SelectedIndex].Key : "custom";
    private string ProviderName => ProviderBox.SelectedIndex >= 0 ? AgentSettings.Providers[ProviderBox.SelectedIndex].Name : "provider";

    private void ShowProvider()
    {
        BaseUrlBox.IsEnabled = Provider == "custom";
        KeyLabel.Text = $"API KEY ({ProviderName})";
        _models.Clear(); ModelsList.ItemsSource = null;
        FreeOnly.IsChecked = Provider != "custom";
    }

    private async void OnProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || !_loaded) return;
        ShowProvider();
        try { await ShowKeyStateAsync(); } catch (CloudException) { }
    }

    private void OnModelFilter(object sender, RoutedEventArgs e) => FilterModels();

    private void FilterModels()
    {
        if (ModelsList == null) return;
        var q = ModelSearch.Text.Trim();
        ModelsList.ItemsSource = _models.Where(m => (FreeOnly.IsChecked != true || m.Free || m.IsOn)
                                                    && (q.Length == 0 || m.Id.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>The default model box offers the ticked models.</summary>
    private void FillModelBox()
    {
        var text = ModelBox.Text;
        ModelBox.Items.Clear();
        foreach (var m in _enabled) ModelBox.Items.Add(m);
        ModelBox.Text = text.Length > 0 ? text : _enabled.FirstOrDefault() ?? "";
        EnabledText.Text = _enabled.Count == 0 ? "No models ticked yet - everyone uses the default model."
                                               : $"Everyone can pick: {string.Join(", ", _enabled)}";
    }

    // ------------------------------------------------------------------ letterheads
    private async void OnPick(object sender, RoutedEventArgs e)
    {
        if (NameBox == null) return;
        _editing = EditIro.IsChecked == true ? "iro" : "pro";
        await ShowLetterheadAsync();
    }

    private async Task ShowLetterheadAsync()
    {
        var d = Current;
        _filling = true;
        try
        {
            NameBox.Text = d.Name; AccentBox.Text = d.Accent; PaymentBox.Text = d.Payment.Replace("\n", Environment.NewLine);
            FooterBox.Text = d.Footer; PaymentDefaultBox.IsChecked = d.PaymentDefault; DefaultBox.IsChecked = _lh.Default == _editing;
            PlaceBox.SelectedItem = PlaceBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == d.PaymentPlace) ?? PlaceBox.Items[0];
            SourceText.Text = d.HasImage ? (d.Source.Length > 0 ? "From " + d.Source : "Uploaded") : "Nothing uploaded yet.";
        }
        finally { _filling = false; }
        var img = d.HasImage ? await LetterheadStore.ImageAsync(d) : null;
        PageImage.Source = img;
        NoImageText.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;
        DrawArea();
    }

    private void DrawArea()
    {
        var d = Current;
        Canvas.SetLeft(AreaRect, d.X * PW); Canvas.SetTop(AreaRect, d.Y * PH);
        AreaRect.Width = d.W * PW; AreaRect.Height = d.H * PH;
        Canvas.SetLeft(AreaLabel, d.X * PW + 8); Canvas.SetTop(AreaLabel, d.Y * PH + 6);
        AX.Text = Pct(d.X); AY.Text = Pct(d.Y); AW.Text = Pct(d.W); AH.Text = Pct(d.H);
    }

    private static string Pct(double v) => Math.Round(v * 100, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static double? ParsePct(string s) =>
        double.TryParse(s.Trim().TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v / 100 : null;

    private void OnAreaBox(object sender, RoutedEventArgs e)
    {
        var d = Current;
        d.X = ParsePct(AX.Text) ?? d.X; d.Y = ParsePct(AY.Text) ?? d.Y; d.W = ParsePct(AW.Text) ?? d.W; d.H = ParsePct(AH.Text) ?? d.H;
        d.ClampArea(); DrawArea();
    }

    private void OnAreaDown(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = e.GetPosition(Page);
        Page.CaptureMouse();
    }

    private void OnAreaMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } a) return;
        var b = e.GetPosition(Page);
        double x1 = Math.Clamp(Math.Min(a.X, b.X), 0, PW), y1 = Math.Clamp(Math.Min(a.Y, b.Y), 0, PH);
        double x2 = Math.Clamp(Math.Max(a.X, b.X), 0, PW), y2 = Math.Clamp(Math.Max(a.Y, b.Y), 0, PH);
        if (x2 - x1 < 20 || y2 - y1 < 20) return;
        var d = Current;
        d.X = x1 / PW; d.Y = y1 / PH; d.W = (x2 - x1) / PW; d.H = (y2 - y1) / PH;
        DrawArea();
    }

    private void OnAreaUp(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = null; Page.ReleaseMouseCapture();
        Current.ClampArea(); DrawArea();
    }

    private void OnFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_filling || NameBox == null) return;
        var d = Current;
        d.Name = NameBox.Text.Trim(); d.Accent = AccentBox.Text.Trim(); d.Payment = PaymentBox.Text.Replace("\r", "").Trim();
        d.Footer = FooterBox.Text.Trim(); d.PaymentDefault = PaymentDefaultBox.IsChecked == true;
        d.PaymentPlace = (PlaceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? PaymentPlacement.Bottom;
        if (DefaultBox.IsChecked == true) _lh.Default = _editing;
        else if (_lh.Default == _editing) _lh.Default = _editing == "pro" ? "iro" : "pro";
    }

    private async void OnUpload(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Letterhead (A4 page)", Filter = "Letterhead|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.webp|PDF|*.pdf|Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            await Task.Yield();                                    // the wait cursor shows before the page is drawn
            var (hash, img) = LetterheadStore.Import(dlg.FileName);
            Current.Image = hash; Current.Source = Path.GetFileName(dlg.FileName);
            PageImage.Source = img; NoImageText.Visibility = Visibility.Collapsed;
            SourceText.Text = "From " + Current.Source + " - Save letterheads to use it";
            LhStatus.Text = "Now drag on the page where the quotation goes, then Save letterheads.";
        }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { Mouse.OverrideCursor = null; }
    }

    private async void OnSaveLetterheads(object sender, RoutedEventArgs e)
    {
        OnFieldChanged(sender, e);
        LhStatus.Text = "Saving…";
        try
        {
            await LetterheadStore.SaveAsync(_lh);
            _lh = JsonSerializer.Deserialize<LetterheadSettings>(JsonSerializer.Serialize(LetterheadStore.Settings)) ?? new();
            LhStatus.Text = "✔  Letterheads saved - every PC uses them for quotations now.";
        }
        catch (Exception ex) when (ex is CloudException or IOException) { LhStatus.Text = "⚠  " + ex.Message; }
    }

    // ------------------------------------------------------------------ AI assistant
    private AgentSettings ReadAgent() => new()
    {
        Enabled = AgentEnabled.IsChecked == true, BaseUrl = AgentSettings.UrlOf(Provider, BaseUrlBox.Text.Trim().TrimEnd('/')),
        Model = ModelBox.Text.Trim().Length > 0 ? ModelBox.Text.Trim() : _enabled.FirstOrDefault() ?? "",
        Knowledge = KnowledgeBox.Text.Replace("\r", ""), Temperature = 0.2, Provider = Provider, Models = _enabled.ToList(),
    };

    private async void OnSaveAgent(object sender, RoutedEventArgs e)
    {
        var a = ReadAgent();
        if (!Uri.TryCreate(a.BaseUrl, UriKind.Absolute, out var u) || u.Scheme != "https") { AgentStatus.Text = "⚠  The provider URL must start with https://"; return; }
        try { await PromoApi.Instance.SaveSettingAsync("quote_agent", a); AgentStatus.Text = $"✔  Assistant settings saved ({a.Models.Count} models available to everyone)."; }
        catch (CloudException ex) { AgentStatus.Text = "⚠  " + ex.Message; }
    }

    private async void OnSaveKey(object sender, RoutedEventArgs e)
    {
        try
        {
            var set = await PromoApi.Instance.SetProviderKeyAsync(Provider, KeyBox.Password.Trim());
            KeyBox.Clear();
            AgentStatus.Text = set ? $"✔  {ProviderName} key saved on the server - now Load models." : $"{ProviderName} key removed.";
            await ShowKeyStateAsync();
        }
        catch (CloudException ex) { AgentStatus.Text = "⚠  " + ex.Message; }
    }

    private async void OnLoadModels(object sender, RoutedEventArgs e)
    {
        AgentStatus.Text = $"Asking {ProviderName} for its models…";
        try
        {
            await PromoApi.Instance.SaveSettingAsync("quote_agent", ReadAgent());   // the server uses the URL saved here
            var r = await PromoApi.Instance.QuoteAgentAsync(new { action = "models", provider = Provider });
            if (r.TryGetProperty("error", out var err)) { AgentStatus.Text = "⚠  " + err.GetString(); return; }
            var list = new List<ModelItem>();
            if (r.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array)
                foreach (var x in m.EnumerateArray())
                {
                    string id = x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                    if (id.Length == 0) continue;
                    var item = new ModelItem
                    {
                        Provider = Provider, Id = id, Name = x.ValueKind == JsonValueKind.Object && x.TryGetProperty("name", out var n) ? n.GetString() ?? id : id,
                        Free = x.ValueKind == JsonValueKind.Object && x.TryGetProperty("free", out var f) && f.ValueKind == JsonValueKind.True,
                    };
                    item.IsOn = _enabled.Contains(item.Spec);
                    item.Toggled += OnModelToggled;
                    list.Add(item);
                }
            _models = list;
            FilterModels();
            AgentStatus.Text = $"{list.Count} models ({list.Count(x => x.Free)} free) - tick the ones everyone may use, then Save assistant settings.";
        }
        catch (CloudException ex) { AgentStatus.Text = "⚠  " + ex.Message; }
    }

    private void OnModelToggled(ModelItem m)
    {
        if (m.IsOn) { if (!_enabled.Contains(m.Spec)) _enabled.Add(m.Spec); }
        else _enabled.Remove(m.Spec);
        if (ModelBox.Text.Trim().Length == 0 || (!m.IsOn && ModelBox.Text.Trim() == m.Spec)) ModelBox.Text = _enabled.FirstOrDefault() ?? "";
        FillModelBox();
    }

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        AgentStatus.Text = "Testing…";
        try
        {
            await PromoApi.Instance.SaveSettingAsync("quote_agent", ReadAgent());
            var r = await PromoApi.Instance.QuoteAgentAsync(new { action = "test", model = ModelBox.Text.Trim() });
            if (r.TryGetProperty("error", out var err)) { AgentStatus.Text = "⚠  " + err.GetString(); return; }
            AgentStatus.Text = $"✔  {r.GetProperty("model").GetString()} answered: {(r.TryGetProperty("reply", out var rp) ? rp.GetString() : "")}";
        }
        catch (CloudException ex) { AgentStatus.Text = "⚠  " + ex.Message; }
    }

    private void OnLoadKnowledge(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Price list / terms (text)", Filter = "Text|*.txt;*.csv;*.md;*.tsv|All files|*.*" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var text = File.ReadAllText(dlg.FileName);
            if (text.Length > 30000) { text = text[..30000]; AgentStatus.Text = "The file was long - the first 30,000 characters were taken."; }
            KnowledgeBox.Text = text;
        }
        catch (IOException ex) { AgentStatus.Text = "⚠  " + ex.Message; }
    }
}
