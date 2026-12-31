using System.Windows;
using System.Windows.Controls;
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
    /// 1.0.4: the order approval switch (off by default, one approver), the approver's order window (sheet, back, PAYS,
    /// Approve / Decline), the formatted Special note, the Home date header, and the Liquid glass look. Offline, made-up orders.
    /// </summary>
    private static void PromoV104(SettingsService s)
    {
        void Part(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { Fail($"1.0.4 {name}: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()}"); }
        }
        try
        {
            Part("approval switch", V104ApprovalSwitch);
            Part("approval window", () => V104ApprovalWindow(s));
            Part("special note", () => V104Note(s));
            Part("home header", V104Header);
            Part("liquid glass", V104Glass);
        }
        finally
        {
            OrderApproval.SetForTest(false);
            if (ShellTheme.Glass) ShellTheme.SetGlass(false);
            ShellTheme.Apply(false); AppSession.SignOut();
        }
    }

    // ------------------------------------------------------------------ order approval: one switch, off by default
    private static void V104ApprovalSwitch()
    {
        var approver = new Profile { Id = "v104-a", DisplayName = "Iresha", Department = "finance", Active = true };
        var admin = new Profile { Id = "v104-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true };
        var other = new Profile { Id = "v104-o", DisplayName = "Janith", Department = "printing", Active = true, CanApproveOrders = true };
        OrderApproval.SetForTest(false);
        bool off = !OrderApproval.CanApprove(approver) && !OrderApproval.CanApprove(admin) && !OrderApproval.CanApprove(other);
        OrderApproval.SetForTest(true, "v104-a", "Iresha");
        bool on = OrderApproval.CanApprove(approver) && OrderApproval.CanApprove(admin) && !OrderApproval.CanApprove(other);
        OrderApproval.SetForTest(true);
        bool adminOnly = OrderApproval.CanApprove(admin) && !OrderApproval.CanApprove(approver);
        OrderApproval.SetForTest(false);
        Check("1.0.4 order approval: off = nobody has Approvals; on = only the chosen approver (and the Admin); the old per-person tick does nothing",
              off && on && adminOnly, $"{off} {on} {adminOnly}");
        Check("1.0.4 approver list shows names (it showed \"ApproverChoice { Id = ... }\")",
              new AdminViewModel.ApproverChoice("x", "Iresha").ToString() == "Iresha", "");

        AppSession.SignedIn(admin);
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var w = new Views.AdminWindow { Left = -4000, Top = -4000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Width = 1200, Height = 860 };
            try
            {
                w.Show(); Pump(); Pump();
                var root = (FrameworkElement)w.Content;
                var sw = Find<CheckBox>(root, "OrderApprovalSwitch");
                bool noTick = Find<CheckBox>(root, "ApproverCheck") == null && !Texts(root).Any(t => t.Contains("Approval before printing"));
                var box = Find<ComboBox>(root, "OrderApproverBox");
                bool names = box != null && box.Items.Cast<object>().All(i => !(i.ToString() ?? "").Contains("ApproverChoice"));
                Check($"1.0.4 Admin → Order flow ({tag}): an Order approval switch (off) with the approver; the old option and the per-person tick are gone",
                      sw != null && sw.IsChecked != true && noTick && names, $"switch {sw?.IsChecked} noTick {noTick} names {names}");
                var vm = (AdminViewModel)w.DataContext;
                vm.TabStorage = true; Pump();
                UiShot(root, "v104_order_flow_" + tag);
            }
            finally { w.Close(); }
        }
    }

    // ------------------------------------------------------------------ the approver's window: sheet, back, PAYS, Approve / Decline
    private static void V104ApprovalWindow(SettingsService s)
    {
        AppSession.SignedIn(new Profile { Id = "v104-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        OrderApproval.SetForTest(true);
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var o = NewOrder(s, SheetLayout.Tops);
            o.OrderNumber = "7201"; o.OrderName = "Lions club"; o.Customer = "Kasun"; o.HasFinance = true;
            o.SetEditable(false);
            var row = new OrderRow { Id = "v104-r", OrderNumber = "7201", OrderName = "Lions club", Customer = "Kasun", OrderTypeName = "T-Shirt",
                                     ApprovedByName = "Senuri", CreatedByName = "Risenta", ApprovalState = "pending" };
            var asked = new List<(bool, string)>();
            var w = Views.OrderSheetWindow.ShowForApproval(o, row, (ok, note) => { asked.Add((ok, note)); return Task.FromResult(true); });
            w.Left = -4000; w.Top = -4000;
            try
            {
                Pump(); Pump();
                var root = (FrameworkElement)w.Content;
                bool bar = w.IsApprovalView && IsShown(Find<Button>(root, "ApproveButton")!) && IsShown(Find<Button>(root, "DeclineButton")!)
                           && Texts(root).Any(t => t.Contains("approved by Senuri") && t.Contains("sent by Risenta"));
                w.OnBackTab(null, null); Pump();
                bool back = o.IsBackSide && !o.IsAdvanceSide;
                w.OnPaysTab(null, null); Pump();
                bool pays = o.IsAdvanceSide;
                UiShot(root, "v104_approve_window_pays_" + tag);
                w.OnSheetTab(null, null); Pump();
                bool sheet = o.IsFrontSide;
                UiShot(root, "v104_approve_window_" + tag);
                var bad = ContrastIssues(root);
                Find<Button>(root, "ApproveButton")!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(); Pump();
                Check($"1.0.4 Approvals → View ({tag}): the order, its back and PAYS in one window; Approve answers it there (no jumping to Order progress)",
                      bar && back && pays && sheet && asked.Count == 1 && asked[0].Item1 && !w.IsVisible, $"bar {bar} back {back} pays {pays} sheet {sheet} asked {asked.Count}");
                Check($"1.0.4 approval window readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
            }
            finally { if (w.IsVisible) w.Close(); }
        }
        OrderApproval.SetForTest(false);
    }

    // ------------------------------------------------------------------ the Special note: bold, highlight, red / blue / black
    private static void V104Note(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Dtf);
        o.OrderNumber = "7301"; o.OrderName = "caps"; o.SpecialNote = "Front logo gold\nBack plain";
        var panel = new Views.Sections.DtfSidePanel { DataContext = o, Width = 220, Height = 360 };
        var w = TestWindow(new Border { Child = panel, Background = Brushes.White, Padding = new Thickness(10) }, 300, 420);
        try
        {
            Pump(); Pump();
            panel.SelectNote(0, 10); panel.FormatBar.Open(); Pump();
            bool toolsWhileEditing = panel.FormatBar.IsOpen;            // 1.0.5 the bar pops up over the selection
            panel.OnBold(null, null); Pump();
            panel.SelectNote(11, 4); panel.OnBlue(null, null); Pump();
            panel.SelectNote(15, 4); panel.OnMark(null, null); Pump();      // offsets count the text only (no line breaks)
            var pieces = RichNote.Parse(o.SpecialNoteFmt);
            bool styled = o.SpecialNote == "Front logo gold\nBack plain"
                          && pieces.Any(p => p.Bold && p.Text.Contains("Front logo")) && pieces.Any(p => p.Colour == "u" && p.Text.Contains("gold"))
                          && pieces.Any(p => p.Marked && p.Text.Contains("Back"));
            UiShot(w.Content as FrameworkElement ?? panel, "v104_special_note_editing");
            var dto = o.CaptureSheet(_ => "img");
            var back = NewOrder(s, SheetLayout.Dtf);
            back.ApplySheet(SheetDto.FromJson(dto.ToJson())!, new Dictionary<string, ImageSource>());
            back.SetEditable(false);
            panel.FormatBar.Close();
            panel.DataContext = back; Pump(); Pump();
            panel.SelectNote(0, 5); panel.FormatBar.Open(); Pump();
            var box = (RichTextBox)panel.FindName("NoteBox");
            var first = box.Document.Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First();
            bool kept = dto.SpecialNoteFmt is { Length: > 0 } && back.SpecialNoteFmt == dto.SpecialNoteFmt && !panel.FormatBar.IsOpen
                        && first.FontWeight == FontWeights.Bold && box.IsReadOnly;
            UiShot(w.Content as FrameworkElement ?? panel, "v104_special_note_submitted");
            Check("1.0.4 Special note: select text → bold, highlight, blue (red / black too); kept with the sheet; the format bar only while editing",
                  toolsWhileEditing && styled && kept, $"tools {toolsWhileEditing} styled {styled} kept {kept} fmt {o.SpecialNoteFmt}");

            // a note changed elsewhere (plain text) is shown plain red, never with old styles on the wrong words
            var doc = new FlowDocument();
            RichNote.Fill(doc, dto.SpecialNoteFmt, "Another note");
            var only = doc.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).ToList();
            Check("1.0.4 Special note: old / changed notes show as plain red text", only.Count == 1 && only[0].Text == "Another note"
                  && only[0].Foreground is SolidColorBrush { Color: var c } && c == RichNote.Red && RichNote.Parse("{broken").Count == 0, "");
        }
        finally { w.Close(); o.Detach(); }
    }

    // ------------------------------------------------------------------ the Home header: the whole date, how far from today
    private static void V104Header()
    {
        var t = new DateTime(2026, 12, 31);
        Check("1.0.4 Home: the chosen day says how far it is from today",
              CalendarViewModel.FromToday(t, t) == "Today" && CalendarViewModel.FromToday(t.AddDays(1), t) == "Tomorrow"
              && CalendarViewModel.FromToday(t.AddDays(3), t) == "In 3 days" && CalendarViewModel.FromToday(t.AddDays(-2), t) == "2 days ago", "");
        Check("1.0.4 Home clock: greeting and week number",
              Views.HomeClock.Greeting(new DateTime(2026, 12, 31, 0, 50, 0)) == "Good night" && Views.HomeClock.Greeting(new DateTime(2026, 12, 31, 9, 0, 0)) == "Good morning"
              && Views.HomeClock.Week(new DateTime(2026, 12, 31)) == 53, Views.HomeClock.Week(new DateTime(2026, 12, 31)).ToString());
        AppSession.SignedIn(new Profile { Id = "v104-h", DisplayName = "Neilee (Admin)", Department = "admin", IsAdmin = true, Active = true });
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            var vm = new CalendarViewModel { Plan = () => null };
            var mc = new Views.MonthCalendar { DataContext = vm, Compact = true, WeekMode = true };
            var clock = new Views.HomeClock { Small = true, Margin = new Thickness(0, 0, 0, 12) };
            var stack = new StackPanel(); stack.Children.Add(clock);
            stack.Children.Add(new Border { Child = mc, Padding = new Thickness(20, 18, 20, 18), CornerRadius = new CornerRadius(18) });
            ((Border)stack.Children[1]).SetResourceReference(Border.BackgroundProperty, "ShellPanel");
            var host = new Border { Child = stack, Width = 380, Padding = new Thickness(12) };
            host.SetResourceReference(Border.BackgroundProperty, "ShellBg");
            var w = TestWindow(host, 400, 560);
            try
            {
                Pump(); Pump();
                var big = (TextBlock)mc.FindName("BigDate");
                bool whole = big != null && big.Text == vm.SelectedBig && big.ActualWidth > 0 && new FormattedTextWidth(big).Fits;
                bool greet = clock.ShownGreeting.StartsWith(Views.HomeClock.Greeting(DateTime.Now)) && clock.ShownGreeting.EndsWith("Neilee");
                bool noGhost = !FindAll<Views.SegmentDigits>(clock).Any(IsShown);
                Check($"1.0.4 Home ({tag}): the whole date shows (not cut), modern clock digits with a greeting (no ghost segments)",
                      whole && greet && noGhost, $"whole {whole} greet '{clock.ShownGreeting}' noGhost {noGhost}");
                var bad = ContrastIssues(host);
                Check($"1.0.4 Home time and calendar readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot(host, "v104_home_time_calendar_" + tag);
            }
            finally { w.Close(); }
        }
    }

    /// <summary>True when a text block shows its whole text (not trimmed with "…").</summary>
    private readonly struct FormattedTextWidth
    {
        public bool Fits { get; }
        public FormattedTextWidth(TextBlock tb)
        {
            var ft = new FormattedText(tb.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize, Brushes.Black, 1.0) { MaxTextWidth = Math.Max(1, tb.ActualWidth) };
            Fits = ft.Height <= tb.ActualHeight + 1;
        }
    }

    // ------------------------------------------------------------------ Liquid glass (off by default)
    private static void V104Glass()
    {
        Check("1.0.4 Liquid glass is off by default", !new UiPrefs().LiquidGlass, "");
        AppSession.SignedIn(new Profile { Id = "v104-g", DisplayName = "Neilee (Admin)", Department = "admin", IsAdmin = true, Active = true });
        ShellTheme.SetGlassConfig(new GlassConfig { Appearance = GlassAppearance.Follow }, save: false);   // 1.0.5: follow day / night here
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark);
            ShellTheme.SetGlass(true); Pump();
            var tag = dark ? "night" : "day";
            var res = Application.Current.Resources;
            // 1.0.5 the glass is drawn (a picture or drawing behind, lit panes, a lit rim) - see SelfTest.V105 for the looks
            bool glass = res["ShellBg"] is TileBrush && res["ShellPanel"] is not SolidColorBrush && res["ShellLine"] is LinearGradientBrush
                         && res["ShellCard"] is GradientBrush;
            var vm = new CalendarViewModel { Plan = () => null };
            var mc = new Views.MonthCalendar { DataContext = vm, Compact = true, WeekMode = true };
            var panel = new Border { Child = mc, Padding = new Thickness(20, 18, 20, 18), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Margin = new Thickness(16) };
            panel.SetResourceReference(Border.BackgroundProperty, "ShellPanel");
            panel.SetResourceReference(Border.BorderBrushProperty, "ShellLine");
            var host = new Grid { Width = 440 };
            host.SetResourceReference(Panel.BackgroundProperty, "ShellBg");
            host.Children.Add(panel);
            var w = TestWindow(host, 460, 420);
            try
            {
                Pump(); Pump();
                UiShot(host, "v104_liquid_glass_" + tag);
                Check($"1.0.4 Liquid glass ({tag}): frosted see-through panels over a soft colour field, a bright glass edge; cards and sheets stay readable",
                      glass, $"bg {res["ShellBg"].GetType().Name} panel {res["ShellPanel"].GetType().Name}");
            }
            finally { w.Close(); }
            ShellTheme.SetGlass(false); Pump();
            Check($"1.0.4 Liquid glass off again ({tag}): the usual solid look", res["ShellBg"] is SolidColorBrush && res["ShellLine"] is SolidColorBrush, "");
        }
    }
}
