using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// 1.0.2: older DTF / Flags sheets fill the side column from the workspace notes, the floating glass page bar (30 a page),
    /// tooltips that do not get in the way, and the Admin's personalized daily lines.
    /// (The calendar in the Home area and the update card are tested with 1.0.1 / 1.0.)
    /// </summary>
    private static void PromoV102(SettingsService s)
    {
        try
        {
            V102Workspace(s);
            V102Pages();
            V102Tooltips();
            V102DailyLines();
        }
        catch (Exception ex) { Fail("1.0.2: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally { ShellTheme.Apply(false); AppSession.SignOut(); }
    }

    // ------------------------------------------------------------------ workspace notes → side column
    private static void V102Workspace(SettingsService s)
    {
        var mats = new[] { "Wetlook", "Close Hole", "Honeycomb", "Tricot" };
        var r1 = WorkspaceNotes.Detect(new[] { "cap 30\ntrycote material - press kranna" }, mats, false);
        var r2 = WorkspaceNotes.Detect(new[] { "Logo label", "Navy material blue\nKids sizes", "TOTAL = 8" }, mats, false);
        var r3 = WorkspaceNotes.Detect(new[] { "patch - 8k\nsublimation (34*29)" }, mats, false);
        var r4 = WorkspaceNotes.Detect(new[] { "front logos 10\nback text 10\nprint and press" }, mats, false);
        var r5 = WorkspaceNotes.Detect(new[] { "Right side loop", "cut & print only" }, mats, true);
        var r6 = WorkspaceNotes.Detect(new[] { "Dtf and press\nTotal-22 (t shirt)\nFront logo -22" }, mats, false);
        Check("1.0.2 workspace notes: Qty, Material and the note are found (\"8k\" = 8, trycote = Tricot, a total wins)",
              r1.Qty == "30" && r1.Material == "Tricot" && r1.Note == "cap\nPress kranna"
              && r2.Qty == "8" && r2.Material == "Navy" && r2.Used.SequenceEqual(new[] { 1, 2 }) && r2.Note == "Blue\nKids sizes"
              && r3.Qty == "8" && r3.Note == "patch\nsublimation (34*29)"
              && r4.Qty == "10" && r4.Note == "front logos 10\nback text 10\nprint and press"
              && r5.Qty == "" && r5.Material == "" && r5.Used.Count == 2 && r5.Note == "Right side loop\ncut & print only"
              && r6.Qty == "22" && r6.Note.StartsWith("Dtf and press\n(t shirt)"),
              $"{r1.Qty}/{r1.Material}/{r1.Note.Replace('\n', '|')} · {r2.Qty}/{r2.Material}/{string.Join(",", r2.Used)}/{r2.Note.Replace('\n', '|')} · {r3.Qty}/{r3.Note.Replace('\n', '|')} · {r4.Qty} · {r5.Note.Replace('\n', '|')} · {r6.Qty}/{r6.Note.Replace('\n', '|')}");

        // an older DTF sheet: opened for editing, the side column fills and the moved text boxes leave the workspace
        var o = NewOrder(s, SheetLayout.Dtf);
        o.OrderNumber = "9901"; o.Customer = "Test customer"; o.OrderName = "caps";
        o.Workspace.Items.Add(CanvasItem.NewImage(new DrawingImage(new GeometryDrawing(Brushes.Gray, null, new RectangleGeometry(new Rect(0, 0, 10, 10)))), 430, 60, 260, 200));
        o.Workspace.Items.Add(CanvasItem.NewText("Me logo eka front ekata", 80, 250));
        o.Workspace.Items.Add(CanvasItem.NewText("cap 50\nprint press\ntricot material (43*29)", 320, 40));
        o.SetEditable(false); o.SetEditable(true); Pump();
        var img = o.Workspace.Items.First(i => !i.IsText);
        Check("1.0.2 DTF: opening an older sheet for editing fills Qty / Material / Special note, moves only those notes, nothing hidden behind the column",
              o.DtfQty == "50" && o.DtfMaterial == "Tricot" && o.SpecialNote == "cap\nprint press\n(43*29)"
              && o.Workspace.Items.Count == 2 && o.Workspace.Items.Any(i => i.Text == "Me logo eka front ekata") && img.X + img.W <= OrderViewModel.WorkspaceVisibleWidth + 0.5,
              $"{o.DtfQty} | {o.DtfMaterial} | {o.SpecialNote.Replace('\n', '|')} | items {o.Workspace.Items.Count} | image right {img.X + img.W:0}");
        Check("1.0.2 DTF: the fill happens once (a second edit leaves the sheet as the person corrected it)", !o.FillSideFromWorkspace() || o.Workspace.Items.Count(i => i.IsText) == 1, "");

        // Flags: the note under the flag sizes (the flag qty and materials stay in their own places)
        var f = NewOrder(s, SheetLayout.Flags);
        f.OrderNumber = "9902";
        f.Workspace.Items.Add(CanvasItem.NewText("Right side 2inch loop", 300, 40));
        bool filled = f.FillSideFromWorkspace();
        Check("1.0.2 Flags: the workspace notes go to the Special note under the flag sizes; it is saved with the sheet",
              filled && f.SpecialNote == "Right side 2inch loop" && f.DtfQty == "" && f.Workspace.Items.Count == 0 && f.CaptureSheet(_ => "img").SpecialNote == "Right side 2inch loop", f.SpecialNote);
        foreach (var dark in new[] { false })
        {
            ShellTheme.Apply(dark);
            var page = new Border { Width = 840, Height = f.DisplayHeight, Background = Brushes.White, Child = new Views.Sections.OrderSheetView { DataContext = f } };
            var w = TestWindow(page, 900, 700);
            try
            {
                Pump(); Pump();
                var note = FindAll<Views.Sections.DtfSidePanel>(page).FirstOrDefault(p => p.Name == "FlagNote" && IsShown(p));
                var t = note != null ? Texts(note) : new List<string>();
                Check("1.0.2 Flags sheet: SPECIAL NOTE under the flag sizes (no Material / Qty there)", note != null && t.Contains("SPECIAL NOTE") && !t.Contains("QTY") && !t.Contains("MATERIAL"), string.Join(" | ", t));
                UiShot(page, "v102_flags_note");
            }
            finally { w.Close(); }
        }
    }

    // ------------------------------------------------------------------ the floating glass page bar
    private static void V102Pages()
    {
        var p = new Pager();
        p.Total = 95;
        bool a = p.PageCount == 4 && p.RangeText == "1–30 of 95" && p.Buttons.Count == 4 && !p.CanPrev && p.CanNext;
        int changed = 0; p.PageChanged += () => changed++;
        p.Page = 4;
        bool b = p.RangeText == "91–95 of 95" && p.Slice(Enumerable.Range(1, 95)).SequenceEqual(Enumerable.Range(91, 5)) && changed == 1 && !p.CanNext;
        p.Total = 40;
        bool c = p.Page == 2 && changed == 1;
        p.Total = 600; p.Page = 10;
        bool d = p.Buttons.Select(x => x.Label).SequenceEqual(new[] { "1", "…", "9", "10", "11", "…", "20" });
        Check("1.0.2 pages: 30 a page, ‹ 1 … 9 10 11 … 20 ›, a shorter list keeps a page that still exists", a && b && c && d,
              $"{a} {b} {c} {string.Join(" ", p.Buttons.Select(x => x.Label))}");

        AppSession.SignedIn(new Profile { Id = "v102-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var host = new ProgressHost();
        var now = DateTimeOffset.Now;
        var stages = new List<string> { "design", "printing", "sewing_bundling" };
        host.Progress.Update(Enumerable.Range(0, 75).Select(i => new OrderRow
        {
            Id = "g" + i, OrderNumber = (5000 + i).ToString(), OrderName = "order " + i, Customer = "Customer " + (i % 7), Status = "approved", ProductionStatus = "in_production",
            WorkflowStages = stages, CurrentStage = stages[i % 3], ApprovedAt = now.AddMinutes(-i), UpdatedAt = now.AddMinutes(-i),
        }).ToList());
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var tag = dark ? "night" : "day";
            foreach (var mode in new[] { "medium", "list" })
            {
                host.Progress.ViewMode = mode;
                var view = new Views.ProgressView { DataContext = host };
                var w = TestWindow(view, 1180, 820);
                try
                {
                    Pump(); Pump();
                    var bar = FindAll<Views.GlassPager>(view).FirstOrDefault(IsShown);
                    var labels = bar == null ? new List<string>() : FindAll<Button>(bar).Where(IsShown).Select(x => x.Content as string ?? "").Where(x => x.Length > 0 && char.IsDigit(x[0])).ToList();
                    var prev = bar == null ? null : FindAll<Button>(bar).FirstOrDefault(x => x.Name == "PrevButton");
                    var next = bar == null ? null : FindAll<Button>(bar).FirstOrDefault(x => x.Name == "NextButton");
                    // 1.0.3 only Previous / Next at the bottom right (no numbers); Previous is off on the first page
                    Check($"1.0.3 Order progress pages ({tag}, {mode}): only Previous / Next at the bottom right, 30 orders shown",
                          bar != null && labels.Count == 0 && host.Progress.Items.Count == 30 && bar.ActualHeight <= 40 && prev != null && next != null
                          && !prev.IsEnabled && next.IsEnabled && bar.TranslatePoint(new Point(), view).X > view.ActualWidth / 2,
                          $"bar={bar != null} labels={string.Join(",", labels)} items={host.Progress.Items.Count} prev={prev?.IsEnabled} next={next?.IsEnabled}");
                    if (bar != null)
                    {
                        var bad = ContrastIssues(bar);
                        Check($"1.0.2 page bar readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(4)));
                    }
                    host.Progress.Pager.Page = 2; Pump();
                    UiShot(view, $"v102_progress_pages_{mode}_{tag}");
                    host.Progress.Pager.Page = 1;
                }
                finally { w.Close(); }
            }
        }
        var pay = new PaymentsViewModel();
        Check("1.0.2 Payments: the same page bar (30 a page) on the payment lists", pay.Pager.PageSize == 30, "");
        AppSession.SignOut();
    }

    // ------------------------------------------------------------------ tooltips
    private static void V102Tooltips()
    {
        var btn = new Button { Content = "x", ToolTip = "Save (Ctrl+S)" };
        var place = TipRules.Place(new Size(100, 30), new Size(40, 30), new Point());
        Check("1.0.2 tooltips: open after 500 ms, the next one at once (within 300 ms), centred 7 px below the button or flipped above it",
              ToolTipService.GetInitialShowDelay(btn) == 500 && ToolTipService.GetBetweenShowDelay(btn) == 300 && ToolTipService.GetPlacement(btn) == PlacementMode.Custom
              && place.Length == 2 && place[0].Point == new Point(-30, 31) && place[1].Point == new Point(-30, -31),
              $"{ToolTipService.GetInitialShowDelay(btn)} {ToolTipService.GetBetweenShowDelay(btn)} {ToolTipService.GetPlacement(btn)} {place[0].Point} {place[1].Point}");
        Check("1.0.2 tooltips: large areas (rows, cards, days) show them at the pointer", TipRules.IsLarge(new Border { Width = 400, Height = 60 }.Also(b => { b.Measure(new Size(999, 999)); b.Arrange(new Rect(0, 0, 400, 60)); }))
              && !TipRules.IsLarge(new Button { Width = 32, Height = 32 }.Also(b => { b.Measure(new Size(99, 99)); b.Arrange(new Rect(0, 0, 32, 32)); })), "");
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var style = Application.Current.TryFindResource(typeof(ToolTip)) as Style;
            var tip = new ToolTip { Style = style, Content = "Save (Ctrl+S)" };
            var root = tip.Template?.LoadContent() as FrameworkElement;
            var border = root == null ? null : FindAll<Border>(root).FirstOrDefault(x => x.MaxWidth > 0 && x.MaxWidth < 1000);
            int arrows = root == null ? 0 : FindAll<System.Windows.Shapes.Path>(root).Count();
            var bg = (Application.Current.TryFindResource("ShellTipBg") as SolidColorBrush)?.Color ?? Colors.Transparent;
            var fg = (Application.Current.TryFindResource("ShellTipText") as SolidColorBrush)?.Color ?? Colors.Transparent;
            double ratio = ContrastOf(bg, fg);
            Check($"1.0.2 tooltips ({(dark ? "night" : "day")}): 13 px text, at most 240 px wide, a small arrow, strong contrast",
                  tip.FontSize == 13 && border?.MaxWidth == 240 && arrows == 2 && ratio >= 7, $"font {tip.FontSize} max {border?.MaxWidth} arrows {arrows} contrast {ratio:0.0}");
        }
    }

    private static double ContrastOf(Color a, Color b)
    {
        static double L(Color c)
        {
            static double ch(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * ch(c.R) + 0.7152 * ch(c.G) + 0.0722 * ch(c.B);
        }
        double l1 = L(a), l2 = L(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static T Also<T>(this T x, Action<T> a) { a(x); return x; }

    // ------------------------------------------------------------------ personalized daily lines
    private static void V102DailyLines()
    {
        Check("1.0.2 daily lines on Home: the line shows who wrote it", MainViewModel.PersonalFrom("Neilee") == "— from Neilee" && MainViewModel.PersonalFrom("") == "— from the Admin", "");
        AppSession.SignedIn(new Profile { Id = "v102-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var user = new Profile { Id = "v102-user", DisplayName = "Kamal Perera", Department = "design", Active = true };
            var stored = new List<DailyLineDto> { new() { Id = "11111111-1111-1111-1111-111111111111", Body = "Good morning, Kamal!", Position = 0, By = "Neilee" } };
            List<DailyLineDto>? sent = null;
            var w = new Views.DailyLinesWindow(user)
            {
                Left = -4000, Top = -4000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                LoadLines = _ => Task.FromResult(stored.Select(l => new DailyLineDto { Id = l.Id, Body = l.Body, Position = l.Position, By = l.By }).ToList()),
                SaveLines = (_, l) => { sent = l.ToList(); stored = sent.Select((x, i) => new DailyLineDto { Id = x.Id ?? Guid.NewGuid().ToString(), Body = x.Body, Position = i, By = "Neilee" }).ToList(); return Task.FromResult(sent.Count); },
            };
            try
            {
                w.Show(); Pump(); Pump();
                var tag = dark ? "night" : "day";
                w.AddOrUpdate("Keep going, the week is nearly done.\n\nYour designs made the customer happy yesterday.");
                w.AddOrUpdate("Lunch is on the team on Friday");
                int afterAdd = w.Lines.Count;
                w.Edit(w.Lines.Count - 1); w.AddOrUpdate("Lunch is on the team on Friday!");
                w.Delete(w.Lines.Count - 2);
                bool editOk = w.Lines.Last().Body == "Lunch is on the team on Friday!" && !w.Lines.Any(l => l.Body.StartsWith("Your designs"));
                var saved = w.SaveAsync(); for (int i = 0; i < 20 && !saved.IsCompleted; i++) { Pump(); System.Threading.Thread.Sleep(10); }
                Check($"1.0.2 daily lines ({tag}): several lines are added at once, a line is edited and one deleted, and the whole list is saved for that person",
                      afterAdd >= 3 && editOk && saved.IsCompleted && saved.Result && sent != null && sent.Count == w.Lines.Count
                      && sent.Last().Body == "Lunch is on the team on Friday!" && w.Status.Contains("Saved"),
                      $"added {afterAdd}, edit {editOk}, sent {sent?.Count}, status {w.Status}");
                var bad = ContrastIssues((FrameworkElement)w.Content);
                Check($"1.0.2 daily lines window readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(5)));
                UiShot((FrameworkElement)w.Content, "v102_daily_lines_" + tag);
            }
            finally { w.AskOnClose = false; w.Close(); }
        }
        AppSession.SignOut();
    }
}
