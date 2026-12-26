using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.7.1: the refined day / night palette, the wave when switching, calendar colours, the welcome name, the daily lines,
    /// the marketing team, the Designer / Marketing / Order advantage reports and the forgotten-order question.
    /// </summary>
    private static void PromoV071(SettingsService s)
    {
        try
        {
            V071Palette();
            V071Ripple();
            V071Calendar();
            V071Home();
            V071Quotes();
            V071Marketing();
            V071Reports();
            V071Forgotten();
        }
        catch (Exception ex) { Fail("v0.7.1: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally { ShellTheme.SetAccent(Accent.DefaultKey, ""); ShellTheme.Apply(false); AppSession.SignOut(); MarketingTeam.SetForTest(Array.Empty<string>()); AdvantageRules.Use(null); }
    }

    private static Color Res(string key) => (Application.Current.Resources[key] as SolidColorBrush)?.Color ?? Colors.Transparent;
    private static string HexOf(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static void V071Palette()
    {
        ShellTheme.SetAccent("gold", "");          // 1.0 these checks are for the PromoSys gold accent (the default is now Ocean blue)
        ShellTheme.Apply(false); Pump();
        // v0.7.2 premium neutral / silver day palette
        var day = new[] { ("ShellBg", "#F3F4F6"), ("ShellSide", "#EAECEF"), ("ShellPanel", "#F7F8FA"), ("ShellCard", "#FFFFFF"), ("ShellRaised", "#F5F6F8"),
                          ("ShellInput", "#FFFFFF"), ("ShellLine", "#D8DEE6"), ("ShellLineSoft", "#E6E9EE"), ("ShellText", "#202936"), ("ShellMuted", "#586576"), ("Brand", "#C89420") };
        var wrong = day.Where(x => HexOf(Res(x.Item1)) != x.Item2).Select(x => $"{x.Item1}={HexOf(Res(x.Item1))}").ToList();
        Check("v0.7.2 day colours: soft neutral background, silver sidebar, white cards, slate text, golden accent", wrong.Count == 0, string.Join(", ", wrong));
        bool dayNotWhite = Res("ShellBg") != Colors.White && Res("ShellSide") != Colors.White;
        var dayIssues = new List<string>();
        foreach (var bg in new[] { "ShellCard", "ShellRow", "ShellBg", "ShellRaised", "ShellSide" })
            foreach (var fg in new[] { "ShellText", "ShellMuted", "ShellFaint", "BrandText", "ShellRed", "ShellGreen", "ShellAmber", "ShellBlue", "ShellTeal", "ShellOrange" })
            {
                var r = ColorMath.Contrast(Res(fg), Res(bg));
                if (r < 4.5) dayIssues.Add($"{fg} on {bg} {r:0.0}");
            }
        Check("v0.7.2 day: the background is not plain white; every text colour readable (4.5:1) on every surface", dayNotWhite && dayIssues.Count == 0, string.Join(", ", dayIssues));

        ShellTheme.Apply(true); Pump();
        // 1.0.1 a darker, near-black night (like the new design)
        var night = new[] { ("ShellBg", "#08090C"), ("ShellSide", "#06080A"), ("ShellPanel", "#0C0F13"), ("ShellCard", "#11151B"), ("ShellRaised", "#161B23"),
                            ("ShellInput", "#0E1217"), ("ShellLine", "#232B36"), ("ShellLineSoft", "#1A2029"), ("ShellText", "#F4F6FA"), ("ShellMuted", "#A6B1C0"),
                            ("ShellFaint", "#808B9C"), ("Brand", "#F5BE36"), ("ShellTeal", "#36C8B2"), ("ShellBlue", "#559BFA") };
        wrong = night.Where(x => HexOf(Res(x.Item1)) != x.Item2).Select(x => $"{x.Item1}={HexOf(Res(x.Item1))}").ToList();
        Check("1.0.1 night colours: near-black surfaces, silver text, golden, teal and blue accents", wrong.Count == 0, string.Join(", ", wrong));
        var nightIssues = new List<string>();
        foreach (var bg in new[] { "ShellCard", "ShellRow", "ShellRaised", "ShellBg", "ShellSide" })
            foreach (var fg in new[] { "ShellText", "ShellMuted", "ShellFaint", "BrandText", "ShellRed", "ShellGreen", "ShellAmber", "ShellBlue", "ShellTeal", "ShellOrange" })
            {
                var r = ColorMath.Contrast(Res(fg), Res(bg));
                if (r < 4.5) nightIssues.Add($"{fg} on {bg} {r:0.0}");
            }
        Check("v0.7.1 night: no pure black; text readable (4.5:1)", Res("ShellBg") != Colors.Black && Res("ShellSide") != Colors.Black && nightIssues.Count == 0, string.Join(", ", nightIssues));

        // every new token exists in both modes (start values in Shell.xaml too)
        var keys = new[] { "ShellRow", "ShellPurple", "TintTeal", "TintTealLine", "TintBlue", "TintRed", "TintPurple", "IconTeal", "StageDone", "StageCurrent", "StageComplete",
                           "ShellLineSoft", "ShellSuccess", "ShellWarning", "ShellError", "ShellInfo", "ShellHover", "ShellActive", "ShellFocus", "ShellDisabled", "ShellOrange" };
        var missing = keys.Where(k => Application.Current.Resources[k] is not SolidColorBrush).ToList();
        ShellTheme.Apply(false); Pump();
        missing.AddRange(keys.Where(k => Application.Current.Resources[k] is not SolidColorBrush).Select(k => k + " (day)"));
        Check("v0.7.1 theme tokens: tinted cards, icon circles, progress colours (both modes)", missing.Count == 0, string.Join(", ", missing));
        // v0.7.2 a keyboard focus ring for every control, in the focus colour
        var focus = Application.Current.TryFindResource(SystemParameters.FocusVisualStyleKey) as Style;
        Check("v0.7.2 clear keyboard focus ring everywhere", focus != null, "");
        Check("v0.7.2 text on the golden accent readable (both modes)", ColorMath.Contrast(Res("OnBrand"), Res("Brand")) >= 4.5, $"{ColorMath.Contrast(Res("OnBrand"), Res("Brand")):0.0}");
        // tinted shortcut cards: calm (close to the card colour), not saturated
        var tint = Res("TintTeal"); var card = Res("ShellCard");
        Check("v0.7.1 shortcut cards are softly tinted, not saturated", Math.Abs(tint.R - card.R) + Math.Abs(tint.G - card.G) + Math.Abs(tint.B - card.B) < 60, HexOf(tint));
    }

    private static void V071Ripple()
    {
        Window? w = null;
        bool motion = Motion.Enabled;
        try
        {
            Motion.Enabled = true;
            ShellTheme.Apply(false);
            var root = new Grid();
            root.SetResourceReference(Panel.BackgroundProperty, "ShellBg");
            root.Children.Add(new TextBlock { Text = "Theme wave", FontSize = 30, Margin = new Thickness(40) });
            w = new Window { Width = 900, Height = 600, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = root };
            w.Show(); Pump();
            int before = root.Children.Count;
            ThemeRipple.Switch(true, w, new Point(860, 30));
            bool layer = root.Children.Count == before + 1 && ThemeRipple.IsBusy;
            bool appliedAtOnce = ShellTheme.IsDark;          // all components change together, under the wave
            // rapid clicks: back to day, then night again - only the last wish counts, nothing breaks
            ThemeRipple.Switch(false, w); ThemeRipple.Switch(true, w); ThemeRipple.Switch(false, w);
            bool stillOne = root.Children.Count == before + 1;
            var until = DateTime.Now.AddSeconds(6);
            while ((ThemeRipple.IsBusy || root.Children.Count != before) && DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(15); }
            Check("v0.7.1 day / night: one overlay, the new colours at once, rapid clicks queued, ends in the last choice",
                  layer && appliedAtOnce && stillOne && !ThemeRipple.IsBusy && root.Children.Count == before && !ShellTheme.IsDark,
                  $"layer={layer} applied={appliedAtOnce} one={stillOne} busy={ThemeRipple.IsBusy} children={root.Children.Count} dark={ShellTheme.IsDark}");
            Check("1.0.1 day / night: the snapshot fade (200-300 ms)", ThemeRipple.FadeMs is >= 200 and <= 300, ThemeRipple.FadeMs.ToString());

            // animations off: an instant swap
            Motion.Enabled = false;
            var t0 = DateTime.Now;
            ThemeRipple.Switch(true, w);
            until = DateTime.Now.AddSeconds(2);
            while (ThemeRipple.IsBusy && DateTime.Now < until) { Pump(); System.Threading.Thread.Sleep(10); }
            Check("v0.7.1 theme switch with animations off: instant, nothing left behind", ShellTheme.IsDark && !ThemeRipple.IsBusy && root.Children.Count == before
                  && (DateTime.Now - t0).TotalMilliseconds < 1500, $"{(DateTime.Now - t0).TotalMilliseconds:0} ms");
        }
        finally { Motion.Enabled = motion; w?.Close(); ShellTheme.Apply(false); }
    }

    private static void V071Calendar()
    {
        var levels = new[] { "none", "low", "moderate", "high", "full", "over" };
        // v0.7.2 night: the original calendar colours (as in v0.7.0); day: deeper tones of the same colours
        ShellTheme.Apply(true);
        Check("v0.7.2 calendar night colours as before (v0.7.0)", string.Join(",", levels.Select(BbColors.Hex)) == "#8B8B8B,#3B82F6,#14B8A6,#EAB308,#F97316,#EF4444",
              string.Join(",", levels.Select(BbColors.Hex)));
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark);
            var hex = levels.Select(BbColors.Hex).ToList();
            var card = Res("ShellCard");
            var weak = levels.Skip(1).Where(l => ColorMath.Contrast(((SolidColorBrush)BbColors.Solid(l)).Color, card) < 3.0).ToList();
            Check($"v0.7.2 calendar heatmap ({(dark ? "night" : "day")}): No work · Light · Normal · Busy · Very busy · Over capacity distinct, 3:1 on the cards",
                  hex.Distinct().Count() == 6 && weak.Count == 0, string.Join(", ", hex) + " weak: " + string.Join(",", weak));
            var badgeBad = levels.Skip(1).Where(l => ColorMath.Contrast(((SolidColorBrush)new DayCell { Level = l }.BadgeFore).Color, ((SolidColorBrush)BbColors.Solid(l)).Color) < 3.0).ToList();
            Check($"v0.7.2 calendar day counts readable ({(dark ? "night" : "day")})", badgeBad.Count == 0, string.Join(",", badgeBad));
        }
        ShellTheme.Apply(false);
    }

    private static void V071Home()
    {
        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark);
            AppSession.SignedIn(new Profile { Id = "v071-home", DisplayName = "Neilee Perera", Department = "admin", IsAdmin = true, Active = true });
            var vm = new MainViewModel();
            Window? w = null;
            try
            {
                var home = new Views.HomeView { DataContext = vm };
                home.SetResourceReference(Control.BackgroundProperty, "ShellBg");
                w = new Window { Width = 1400, Height = 900, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
                                 Content = home };
                w.SetResourceReference(Control.BackgroundProperty, "ShellBg");
                w.Show(); Pump(); Pump();
                var line = FindAll<TextBlock>((DependencyObject)w.Content).FirstOrDefault(t => t.Name == "WelcomeLine");
                var runs = line?.Inlines.OfType<Run>().ToList() ?? new();
                var name = runs.FirstOrDefault(r => r.Text == "Neilee");
                var nameColor = (name?.Foreground as SolidColorBrush)?.Color;
                var quote = FindAll<TextBlock>((DependencyObject)w.Content).FirstOrDefault(t => t.Name == "QuoteLine");
                Check($"v0.7.1 Home ({(dark ? "night" : "day")}): the name in the accent colour, apart from the daily line",
                      name != null && nameColor == Res("BrandText") && quote != null && (quote.Foreground as SolidColorBrush)?.Color != nameColor,
                      string.Join(" | ", runs.Select(r => r.Text)));
                var bad = ContrastIssues((FrameworkElement)w.Content);
                Check($"v0.7.1 Home readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot((FrameworkElement)w.Content, "v071_home_" + (dark ? "night" : "day"));
            }
            finally { w?.Close(); vm.Stop(); AppSession.SignOut(); }
        }
    }

    private static void V071Quotes()
    {
        var lines = DailyQuote.Lines;
        var cliche = new[] { "journey", "unlock", "embrace", "delve", "tapestry", "leverage", "synergy", "you've got this", "believe in yourself", "dream big", "never give up" };
        var bad = lines.Where(l => cliche.Any(c => l.Contains(c, StringComparison.OrdinalIgnoreCase))).ToList();
        Check("v0.7.1 daily lines: 40+ original lines, short, no stock phrases", lines.Length >= 40 && lines.All(l => l.Length is > 15 and <= 120) && bad.Count == 0
              && lines.Distinct(StringComparer.OrdinalIgnoreCase).Count() == lines.Length, string.Join(" | ", bad) + $" ({lines.Length}, longest {lines.Max(l => l.Length)})");
        var seen = new List<int>();
        var round = Enumerable.Range(0, lines.Length).Select(_ => DailyQuote.Next(seen)).ToList();
        var next = DailyQuote.Next(seen);
        Check("v0.7.1 daily lines: every line once before any repeats, never the same line twice in a row",
              round.Distinct().Count() == lines.Length && next != round[^1], $"{round.Distinct().Count()} of {lines.Length}");
    }

    private static void V071Marketing()
    {
        MarketingTeam.SetForTest(new[] { "Senuri", "Kavindu" });
        Check("v0.7.1 marketing team: members (any case)", MarketingTeam.IsMember("senuri") && MarketingTeam.IsMember(" Kavindu ") && !MarketingTeam.IsMember("Order Clerk"), "");
        AppSession.SignedIn(new Profile { Id = "v071-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        bool admin = MarketingTeam.CanManage;
        AppSession.SignedIn(new Profile { Id = "v071-dsg", DisplayName = "Isuru", Department = "design", StagePermissions = { "design" }, Active = true });
        bool designer = MarketingTeam.CanManage;
        Check("v0.7.1 marketing team: the Admin (Owners, Order Clerk) mark members, not the departments", admin && !designer, $"admin={admin} design={designer}");
        AppSession.SignedIn(new Profile { Id = "v071-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var had = SettingsService.Instance.Coordinators.ToList();
        Views.OptionsManagerWindow? win = null;
        try
        {
            foreach (var n in new[] { "Senuri", "Kavindu", "Order Desk" }) if (!SettingsService.Instance.Coordinators.Contains(n)) SettingsService.Instance.Coordinators.Add(n);
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark);
                win = new Views.OptionsManagerWindow("coordinators") { Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false };
                win.Show(); Pump();
                var list = (ListBox)win.FindName("Items");
                list.SelectedItem = "Senuri"; Pump(); Pump();
                var row = (FrameworkElement)win.FindName("MarketingRow");
                var box = (CheckBox)win.FindName("MarketingBox");
                var chips = Texts(win).Count(t => t == "MARKETING");
                Check($"v0.7.1 coordinators list ({(dark ? "night" : "day")}): Marketing team member switch and MARKETING chips", row.IsVisible && box.IsChecked == true && chips == 2,
                      $"row={row.IsVisible} checked={box.IsChecked} chips={chips}");
                list.SelectedItem = "Order Desk"; Pump();
                Check("v0.7.1 coordinators list: a coordinator outside the team is not ticked", box.IsChecked == false, "");
                var bad = ContrastIssues((FrameworkElement)win.Content);
                Check($"v0.7.1 coordinators list readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                list.SelectedItem = "Senuri"; Pump();
                UiShot((FrameworkElement)win.Content, "v071_coordinators_" + (dark ? "night" : "day"));
                win.Close(); win = null;
            }
        }
        finally
        {
            win?.Close();
            // the order type editor follows the theme too
            foreach (var dark in new[] { false, true })
            {
                Window? tw = null;
                try
                {
                    ShellTheme.Apply(dark);
                    tw = new Views.OrderTypesWindow { Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false };
                    tw.Show(); Pump(); Pump();
                    var bad = ContrastIssues((FrameworkElement)tw.Content);
                    Check($"v0.7.1 order types editor readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                    UiShot((FrameworkElement)tw.Content, "v071_order_types_" + (dark ? "night" : "day"));
                }
                catch (Exception ex) { Fail("v0.7.1 order types editor: " + ex.GetType().Name + ": " + ex.Message); }
                finally { tw?.Close(); }
            }
            foreach (var n in SettingsService.Instance.Coordinators.ToList()) if (!had.Contains(n)) SettingsService.Instance.Coordinators.Remove(n);
            AppSession.SignOut();
        }
    }

    private static PerfRow V071Row(string no, string name, string type, string layout, decimal qty, decimal big, string designer, string coordinator, string by,
                                   DateTime ordered, DateTime? designDone, decimal total, decimal paid, decimal pending = 0, bool done = false) => new()
    {
        Id = "v071-" + no, OrderNumber = no, OrderName = name, Customer = "Customer " + no, OrderType = type, Layout = layout, Qty = qty, BigQty = big,
        Designer = designer, Coordinator = coordinator, EnteredBy = by, OrderDate = ordered, DesignDoneOn = designDone, Total = total, Paid = paid, Pending = pending,
        Status = "approved", ProductionStatus = done ? "completed" : "in_production",
    };

    private static void V071Reports()
    {
        AdvantageRules.Use(null);
        var r = AdvantageRules.Current;
        var ranks = new (string type, string layout, decimal qty, decimal big, int want)[]
        {
            ("T-SHIRT ORDER", "Tops", 20, 0, 3), ("EMB", "Tops", 12, 0, 3), ("Jacket Order", "Jacket", 8, 0, 3),
            ("Cut and Print", "Tops", 30, 0, 2), ("Print and Press", "Tops", 40, 2, 2),
            ("Cut and Print", "Tops", 150, 0, 3), ("Print and Press", "Tops", 60, 25, 3),
            ("FLAGS", "Flags", 500, 0, 1), ("CAP Order Type", "Dtf", 300, 0, 1), ("Applic logo", "Dtf", 50, 0, 1), ("Jersey numbers", "Tops", 40, 0, 1), ("Mystery job", "", 10, 0, 1),
        };
        var wrong = ranks.Where(x => r.Rank(x.type, x.layout, x.qty, x.big).Level != x.want).Select(x => $"{x.type} {x.qty}/{x.big} → {r.Rank(x.type, x.layout, x.qty, x.big).Level}").ToList();
        Check("v0.7.1 order advantage: GMT and big quantities High, C&P / P&P Medium, flags / DTF / caps / applique / numbers / uncommon Low", wrong.Count == 0, string.Join(", ", wrong));
        var pvm0 = new PerformanceReportsViewModel { HighQtyText = "abc", BigQtyText = "5" };
        var bad = pvm0.RulesFromBoxes(out var err);
        pvm0.HighQtyText = "60"; pvm0.HighWords = "T-Shirt, Polo"; pvm0.MediumWords = "cut and print"; pvm0.LowWords = "flag";
        var ok = pvm0.RulesFromBoxes(out _);
        Check("v0.7.1 order advantage rules can be changed (and a wrong number is caught)", bad == null && err.Length > 0 && ok is { HighQty: 60, BigQty: 5 } && ok.High.SequenceEqual(new[] { "t-shirt", "polo" })
              && ok.Rank("Cut and Print", "Tops", 70, 0).Level == 3, err);

        var month = new DateTime(2026, 11, 1);
        var rows = new List<PerfRow>
        {
            V071Row("1301", "School house tees", "T-SHIRT ORDER", "Tops", 120, 30, "Isuru", "Senuri", "Order Desk", month.AddDays(2), month.AddDays(4), 156000, 100000, 20000),
            V071Row("1302", "Club jerseys", "Print and Press", "Tops", 45, 4, "Isuru", "Kavindu", "Order Desk", month.AddDays(5), month.AddDays(6), 58500, 58500, 0, true),
            V071Row("1303", "Satin flags", "FLAGS", "Flags", 30, 0, "Nadeeja", "Senuri", "Order Desk", month.AddDays(8), month.AddDays(9), 48000, 0),
            V071Row("1304", "Caps", "CAP Order Type", "Dtf", 60, 0, "From the customer", "Walk-in", "Order Desk", month.AddDays(10), null, 30000, 30000),
            V071Row("1305", "Cut and print vests", "Cut and Print", "Tops", 25, 0, "Nadeeja", "Senuri", "Senuri", month.AddDays(12), month.AddDays(14), 22500, 10000),
            // ordered in October, design finished in November: counts for the designer, not for November's sales
            V071Row("1290", "October hoodies", "Jacket Order", "Jacket", 15, 3, "Nadeeja", "Senuri", "Order Desk", month.AddDays(-5), month.AddDays(1), 67500, 67500),
        };
        var pvm = new PerformanceReportsViewModel();
        pvm.UseRows(rows, month);
        var isuru = pvm.Tabs.FirstOrDefault(t => t.Name == "Isuru"); var nadeeja = pvm.Tabs.FirstOrDefault(t => t.Name == "Nadeeja");
        Check("v0.7.1 designer report: designs finished in the month per designer (Isuru, Nadeeja), the customer's own designs left out",
              isuru?.Count == 2 && nadeeja?.Count == 3 && pvm.Tabs.All(t => !t.Name.Contains("customer", StringComparison.OrdinalIgnoreCase)) && pvm.Tabs.First().Selected,
              string.Join(", ", pvm.Tabs.Select(t => $"{t.Name}={t.Count}")));
        pvm.Pick("Nadeeja");
        Check("v0.7.1 designer report: switching designer shows their orders and totals", pvm.Lines.Count == 3 && pvm.CountText == "3" && pvm.QtyText == "70"
              && pvm.Lines.Select(l => l.Row.OrderNumber).Contains("1290"), string.Join(", ", pvm.Lines.Select(l => l.NumberText)) + " qty " + pvm.QtyText);

        MarketingTeam.SetForTest(new[] { "Senuri", "Kavindu" });
        pvm.Mode = PerformanceReportsViewModel.Marketing;
        var senuri = pvm.Tabs.FirstOrDefault(t => t.Name == "Senuri");
        pvm.Pick("Senuri");
        Check("v0.7.1 marketing report: orders the member brought in this month (by coordinator, not who typed them)",
              senuri?.Count == 3 && pvm.Lines.Select(l => l.Row.OrderNumber).OrderBy(x => x).SequenceEqual(new[] { "1301", "1303", "1305" }) && pvm.Tabs.All(t => t.Name != "Walk-in"),
              string.Join(", ", pvm.Tabs.Select(t => $"{t.Name}={t.Count}")) + " / " + string.Join(",", pvm.Lines.Select(l => l.NumberText)));
        Check("v0.7.1 marketing report: monthly sales, received and outstanding (waiting slips apart)",
              pvm.SalesText == "Rs 226,500.00" && pvm.PaidText == "Rs 110,000.00" && pvm.OutstandingText == "Rs 96,500.00" && pvm.PendingText.StartsWith("Rs 20,000.00"),
              $"{pvm.SalesText} / {pvm.PaidText} / {pvm.OutstandingText} / {pvm.PendingText}");

        // v0.7.2 no Order advantage tab: each person's month by level, and sort choices
        Check("v0.7.2 marketing: High / Medium / Low of the month", pvm.HighCount == 1 && pvm.MediumCount == 1 && pvm.LowCount == 1, $"{pvm.HighCount}/{pvm.MediumCount}/{pvm.LowCount}");
        pvm.Sort = PerformanceReportsViewModel.SortAdvantage;
        var adv = string.Join(",", pvm.Lines.Select(l => l.Row.OrderNumber));
        pvm.Sort = PerformanceReportsViewModel.SortNumber;
        var num = string.Join(",", pvm.Lines.Select(l => l.Row.OrderNumber));
        pvm.Sort = PerformanceReportsViewModel.SortQty;
        var qty = string.Join(",", pvm.Lines.Select(l => l.Row.OrderNumber));
        Check("v0.7.2 sort by advantage, order number and quantity", adv == "1301,1305,1303" && num == "1305,1303,1301" && qty == "1301,1303,1305", $"adv {adv} / num {num} / qty {qty}");
        pvm.Mode = PerformanceReportsViewModel.Designers;
        pvm.Pick("Nadeeja");
        Check("v0.7.2 designers: how many High, Medium and Low designs in the month", pvm.HighCount == 1 && pvm.MediumCount == 1 && pvm.LowCount == 1 && pvm.Lines.Count == 3,
              $"{pvm.HighCount}/{pvm.MediumCount}/{pvm.LowCount}");
        pvm.Sort = PerformanceReportsViewModel.SortNewest;

        // the views (night and day): readable, then pictures
        foreach (var mode in new[] { PerformanceReportsViewModel.Designers, PerformanceReportsViewModel.Marketing })
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark);
                pvm.Mode = mode;
                if (mode == PerformanceReportsViewModel.Marketing) pvm.Pick("Senuri");
                var view = new Views.PerformanceReportsView { DataContext = pvm, Padding = new Thickness(24) };
                view.SetResourceReference(Control.BackgroundProperty, "ShellBg");
                var w = new Window { Width = 1300, Height = 760, Left = -4000, Top = -4000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = view };
                w.SetResourceReference(Control.BackgroundProperty, "ShellBg");
                try
                {
                    w.Show(); Pump(); Pump();
                    var texts = Texts(view);
                    Check($"v0.7.1 {mode} report view ({(dark ? "night" : "day")}): month, people, totals, orders", texts.Contains("November 2026") && texts.Any(t => t.StartsWith("#1")) && texts.Contains("Newest first")
                          && !texts.Any(t => t.Contains("PerfSort")),
                          string.Join(" | ", texts.Take(16)));
                    var issues = ContrastIssues(view);
                    Check($"v0.7.1 {mode} report readable ({(dark ? "night" : "day")})", issues.Count == 0, string.Join(" | ", issues.Take(6)));
                    UiShot(view, $"v071_report_{mode}_{(dark ? "night" : "day")}");
                }
                finally { w.Close(); }
            }

        // Reports → the new tabs
        var reports = new ReportsViewModel();
        reports.ShowDesigners = true;
        bool d = reports.ShowPerformance && reports.Performance.IsDesigners && !reports.ShowIncome && !reports.ShowFinancial;
        reports.ShowMarketing = true;
        bool m = reports.Performance.IsMarketing && !reports.ShowDesigners;
        reports.ShowIncome = true;
        Check("v0.7.2 Reports: Income · Financial reports · Designers · Marketing (no separate Order advantage tab)", d && m && !reports.ShowPerformance && reports.ShowIncomeTools, $"d={d} m={m}");
    }

    private static OrderRow V071Order(string no, string stage, DateTime activity, DateTime? delivery, string id) => new()
    {
        Id = id, OrderNumber = no, OrderName = "Order " + no, Customer = "Customer " + no, Status = "approved", ProductionStatus = "in_production",
        CurrentStage = stage, ActivityAt = new DateTimeOffset(activity), DeliveryDateText = delivery?.ToString("yyyy-MM-dd"),
        WorkflowStages = new List<string> { Workflow.OrderReceived, Workflow.Design, Workflow.Printing, Workflow.Pressing, Workflow.FinalApproval },
    };

    private static void V071Forgotten()
    {
        var now = new DateTime(2026, 12, 16, 10, 0, 0);
        var rows = new List<OrderRow>
        {
            V071Order("1401", Workflow.Printing, now.AddHours(-40), now.Date.AddDays(3), "f1"),      // printing open 40 h
            V071Order("1402", Workflow.Printing, now.AddHours(-5), now.Date.AddDays(4), "f2"),       // fresh
            V071Order("1403", Workflow.Pressing, now.AddDays(-4), now.Date.AddDays(-3), "f3"),       // pressing, 4 days, late
            V071Order("1404", Workflow.Printing, now.AddHours(-6), now.Date.AddDays(-1), "f4"),      // delivery was yesterday
        };
        rows.Add(new OrderRow { Id = "f5", OrderNumber = "1405", Status = "approved", ProductionStatus = "completed", ActivityAt = new DateTimeOffset(now.AddDays(-9)) });
        var printer = new Profile { Id = "v071-print", DisplayName = "Printer", Department = "printing", StagePermissions = { Workflow.Printing }, Active = true };
        var none = new Dictionary<string, DateTime>();
        var asks = ForgottenOrders.Find(rows, printer, now, none);
        Check("v0.7.1 forgotten orders: a section worker is asked about their own old or late sections only",
              asks.Select(a => a.Row.OrderNumber).OrderBy(x => x).SequenceEqual(new[] { "1401", "1404" }) && asks.All(a => a.Stage == Workflow.Printing && !a.Whole),
              string.Join(", ", asks.Select(a => $"{a.Row.OrderNumber}:{a.Stage}:{a.Why}")));
        var snooze = new Dictionary<string, DateTime> { [ForgottenOrders.Key(printer, asks[0])] = ForgottenOrders.Tomorrow(now) };
        var after = ForgottenOrders.Find(rows, printer, now, snooze);
        var nextDay = ForgottenOrders.Find(rows, printer, ForgottenOrders.Tomorrow(now).AddMinutes(1), snooze);
        Check("v0.7.1 forgotten orders: Ongoing → asked again the next day", after.Count == asks.Count - 1 && nextDay.Count == asks.Count, $"{after.Count} / {nextDay.Count}");
        var finance = new Profile { Id = "v071-fin", DisplayName = "Iresha", Department = "finance", CanFinanceCheck = true, Active = true };
        var fasks = ForgottenOrders.Find(rows, finance, now, none);
        Check("v0.7.3 forgotten orders: never asked of Finance (or anyone without that section's progress access)", fasks.Count == 0,
              string.Join(", ", fasks.Select(a => a.Row.OrderNumber)));
        Check("v0.7.1 forgotten orders: only in working hours, a few at a time, 50 seconds", ForgottenOrders.WorkingHours(now) && !ForgottenOrders.WorkingHours(now.Date.AddHours(21))
              && !ForgottenOrders.WorkingHours(new DateTime(2026, 12, 20, 10, 0, 0)) && ForgottenOrders.PerRound <= 3 && ForgottenOrders.Seconds == Notifier.Seconds, "");

        // the card: picture, order, question, Ongoing / Completed
        Notifier.CloseAll(); Pump();
        foreach (var dark in new[] { false, true })
        {
            ShellTheme.Apply(dark);
            int done = 0, later = 0, timeout = 0;
            var notice = new OrderNotice("Forgotten order?", "1403", "Club jerseys", "Sumedha College", "", StatusBrushes.Amber, "f3", "Delivery was 3 days ago");
            Notifier.AskOrder(notice, "Still ongoing, or is this order completed?", async () => { done++; await Task.Yield(); return null; }, () => later++, () => timeout++, null, 50, test: true);
            Pump();
            var card = Notifier.Cards.LastOrDefault();
            var texts = card == null ? new List<string>() : Texts(card);
            var labels = card == null ? new List<string>() : FindAll<Button>(card).Select(b => b.Content as string ?? "").ToList();
            Check($"v0.7.1 forgotten order card ({(dark ? "night" : "day")}): order, question, Ongoing and Completed",
                  card != null && texts.Any(t => t.Contains("#1403") && t.Contains("Club jerseys")) && texts.Any(t => t.Contains("completed?"))
                  && labels.Contains("Ongoing") && labels.Contains("Completed"), string.Join(" | ", texts.Take(12)) + " / " + string.Join(",", labels));
            if (card?.Content is FrameworkElement fe)
            {
                var bad = ContrastIssues(fe);
                Check($"v0.7.1 forgotten order card readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(fe, "v071_forgotten_card_" + (dark ? "night" : "day"));
                var buttons = FindAll<Button>(fe).ToList();
                var completedBtn = buttons.FirstOrDefault(b => b.Content as string == "Completed");
                completedBtn?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var until = DateTime.Now.AddSeconds(1);
                while (done == 0 && DateTime.Now < until) Pump();
                Pump();
                var after2 = Texts(fe);
                Check($"v0.7.1 forgotten order card: Completed marks it done ({(dark ? "night" : "day")})", done == 1 && later == 0 && after2.Any(t => t.Contains("Marked as completed")),
                      string.Join(" | ", after2.Take(12)));
            }
            Notifier.CloseAll(); Pump();
        }
        // Ongoing, and no answer
        int on = 0, gone = 0;
        Notifier.AskOrder(new OrderNotice("Still on Printing?", "1401", "House tees", "", "", StatusBrushes.Amber), "Is Paper Printing still ongoing, or completed?",
                          () => Task.FromResult<string?>(null), () => on++, () => gone++, null, 50, test: true);
        Pump();
        if (Notifier.Cards.LastOrDefault()?.Content is FrameworkElement c2)
            FindAll<Button>(c2).FirstOrDefault(b => b.Content as string == "Ongoing")?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Notifier.CloseAll(); Pump();
        int timedOut = 0;
        Notifier.AskOrder(new OrderNotice("Forgotten order?", "1402", "Polo", "", "", StatusBrushes.Amber), "Still ongoing?", () => Task.FromResult<string?>(null), () => { }, () => timedOut++, null, 1, test: true);
        var t2 = DateTime.Now.AddSeconds(3);
        while (timedOut == 0 && DateTime.Now < t2) { Pump(); System.Threading.Thread.Sleep(20); }
        Check("v0.7.1 forgotten order card: Ongoing snoozes, no answer asks again later", on == 1 && gone == 0 && timedOut == 1, $"ongoing={on} gone={gone} timeout={timedOut}");
        Notifier.CloseAll(); Pump();
    }
}
