using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Cloud;
using NexOrderDesk.Models;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// 1.0.1: the DTF side column (Material, Qty, Special note), shared sheet formats, the year calendar, Order progress that
    /// keeps unchanged orders and draws cards a page at a time, the company server time limits, the start-up report, section
    /// transitions that never leave a section half-faded, and the removed options (Admin → Customers, Dark mode / wave).
    /// </summary>
    private static void PromoV101(SettingsService s)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "promosys-v101-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        Views.CalendarNotes.TestFile = Path.Combine(tmp, "notes.json");
        try
        {
            V101Dtf(s);
            V101Formats(s);
            V101Lists();
            V101Small();
            V101Calendar();
        }
        catch (Exception ex) { Fail("1.0.1: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally
        {
            Views.CalendarNotes.TestFile = null;
            ShellTheme.Apply(false); AppSession.SignOut();
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ------------------------------------------------------------------ DTF side column
    private static void V101Dtf(SettingsService s)
    {
        var o = NewOrder(s, SheetLayout.Dtf);
        o.OrderNumber = "1601"; o.Customer = "Kumuduni"; o.OrderName = "dtf caps";
        Check("1.0.1 DTF: Material starts empty; Material, Qty and Special note show while editing", o.DtfMaterial == "" && o.ShowDtfMaterial && o.ShowDtfQty && o.ShowSpecialNote
              && o.DtfMaterialChoices.First() == "", "");
        o.DtfQty = "22"; o.SpecialNote = "Front logo 22\nBack text black";
        var dto = o.CaptureSheet(_ => "img");
        var back = NewOrder(s, SheetLayout.Dtf);
        back.ApplySheet(SheetDto.FromJson(dto.ToJson())!, new Dictionary<string, ImageSource>());
        Check("1.0.1 DTF: Qty and Special note are saved with the sheet and come back", back.DtfQty == "22" && back.SpecialNote.StartsWith("Front logo 22") && back.DtfMaterial == ""
              && dto.DtfQty == "22", $"{back.DtfQty} | {back.SpecialNote}");
        back.SetEditable(false);
        Check("1.0.1 DTF: after submitting, an empty Material is not shown (Qty and the note are)", !back.ShowDtfMaterial && back.ShowDtfQty && back.ShowSpecialNote && back.ShowDtfSide, "");
        var tops = NewOrder(s, SheetLayout.Tops);
        Check("1.0.1 DTF: other formats do not save the DTF fields", tops.CaptureSheet(_ => "img").DtfQty == null, "");
        o.Cloud = new CloudActions(() => Task.CompletedTask, _ => { });
        o.IsAdvanceSide = true; o.RefreshPriceLines(); Pump();
        Check("1.0.1 DTF: PAYS takes the quantity from the sheet's Qty", o.PriceLines.FirstOrDefault(l => l.Key == "manual")?.Qty == 22, o.PriceLines.FirstOrDefault()?.Qty.ToString() ?? "-");
        o.PaysManual = true; Pump();
        Check("1.0.1 DTF: Manual on a DTF sheet = typed items only (no Range / Single)", o.IsPaysManual && !o.ShowRangeButtons && o.PriceLines.All(l => l.IsItem), "");
        o.PaysAuto = true; o.IsAdvanceSide = false;

        foreach (var editable in new[] { true, false })
        {
            o.SetEditable(editable); o.DtfMaterial = editable ? "" : ""; Pump();
            var page = new Border { Width = 840, Height = o.DisplayHeight, Background = Brushes.White, Child = new Views.Sections.OrderSheetView { DataContext = o } };
            var w = TestWindow(page, 900, 700);
            try
            {
                Pump(); Pump();
                var side = FindAll<Views.Sections.DtfSidePanel>(page).FirstOrDefault(IsShown);
                var t = side != null ? Texts(side) : new List<string>();
                Check($"1.0.1 DTF sheet ({(editable ? "editing" : "submitted")}): the side column beside the workspace - Qty and Special note" + (editable ? ", Material" : ", no empty Material"),
                      side != null && t.Contains("QTY") && t.Contains("SPECIAL NOTE") && t.Contains("MATERIAL") == editable, string.Join(" | ", t));
                UiShot(page, "v101_dtf_" + (editable ? "editing" : "submitted"));
            }
            finally { w.Close(); }
        }
    }

    // ------------------------------------------------------------------ shared sheet formats
    private static void V101Formats(SettingsService s)
    {
        var id = "selftest-format-" + Guid.NewGuid().ToString("N")[..6];
        s.OrderTypes.Add(new OrderTypeDef(id, "Hoodie Order", "HOODIE ORDER SPECIFICATION SHEET", "#FFC914", SheetLayout.Jacket, "tshirt"));
        try
        {
            int added = CentralSync.MergeSharedTypes(new[] { new Data.OrderTypeDto { Id = id, Name = "Hoodie Order", SheetTitle = "HOODIE SHEET", AccentHex = "#7C3AED", Layout = "Jacket", Icon = "jacket" } });
            var t = s.OrderTypes.First(x => x.Id == id);
            Check("1.0.1 shared formats: a format made on another PC brings its colour and icon too (not only the name)", added == 0 && t.AccentHex.Equals("#7C3AED", StringComparison.OrdinalIgnoreCase)
                  && t.SheetTitle == "HOODIE SHEET", $"{t.AccentHex} {t.IconKey} {t.SheetTitle}");
            var before = CentralSync.Snapshot();
            t.AccentHex = "#0EA5E9";
            var after = CentralSync.Snapshot();
            Check("1.0.1 shared formats: only the format that changed is shared (an old copy never overwrites someone else's change)",
                  before[id] != after[id] && s.OrderTypes.Where(x => x.Id != id).All(x => before[x.Id] == after[x.Id]), "");
            AppSession.SignedIn(new Profile { Id = "v101-mk", DisplayName = "Senuri", Department = "marketing", SheetRole = "marketing", CanViewSheets = true, Active = true });
            var mvm = new MainViewModel();
            try
            {
                var dto = new SheetDto { TypeId = id, TypeName = "Hoodie Order", Layout = "Jacket", TypeAccent = "#DC2626", TypeIcon = "jacket", SheetTitle = "HOODIE SHEET" };
                var resolved = mvm.ResolveType(id, "Hoodie Order", "Jacket", dto);
                Check("1.0.1 shared formats: an order shows in the colour it was made with, on every PC", resolved.AccentHex.Equals("#DC2626", StringComparison.OrdinalIgnoreCase), resolved.AccentHex);
            }
            finally { mvm.Stop(); }
        }
        finally { s.OrderTypes.Remove(s.OrderTypes.First(x => x.Id == id)); s.Save(); AppSession.SignOut(); }
    }

    // ------------------------------------------------------------------ lists
    private static void V101Lists()
    {
        // the list keeps unchanged items and edits only what changed
        var a = new object(); var b = new object(); var c = new object(); var d = new object();
        var list = new BulkCollection<object>();
        int notices = 0; list.CollectionChanged += (_, _) => notices++;
        list.SyncTo(new[] { a, b, c });
        int first = notices;
        list.SyncTo(new[] { a, c, d });
        bool ok1 = list.SequenceEqual(new[] { a, c, d }) && ReferenceEquals(list[0], a);
        list.SyncTo(new[] { d, c, a });
        bool ok2 = list.SequenceEqual(new[] { d, c, a });
        list.SyncTo(Array.Empty<object>());
        Check("1.0.1 lists: the first fill is one change; later only what changed; any order ends right", first == 1 && ok1 && ok2 && list.Count == 0, $"notices {notices}");

        AppSession.SignedIn(new Profile { Id = "v101-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var pvm = new ProgressViewModel();
        var now = DateTimeOffset.Now;
        var stages = new List<string> { "design", "printing", "sewing_bundling" };
        var rows = Enumerable.Range(0, 300).Select(i => new OrderRow
        {
            Id = "p" + i, OrderNumber = (3000 + i).ToString(), OrderName = "order " + i, Status = "approved", ProductionStatus = "in_production",
            WorkflowStages = stages, CurrentStage = stages[i % 3], ApprovedAt = now.AddMinutes(-i), UpdatedAt = now.AddMinutes(-i),
        }).ToList();
        pvm.ViewMode = "list";
        pvm.Update(rows);
        var keep = pvm.Items.First(x => x.Id == "p10");
        var changedRows = rows.Select(r => r).ToList();
        changedRows[20] = new OrderRow { Id = "p20", OrderNumber = "3020", OrderName = "order 20", Status = "approved", ProductionStatus = "in_production", WorkflowStages = stages, CurrentStage = "printing", ApprovedAt = rows[20].ApprovedAt, UpdatedAt = now.AddMinutes(1) };
        pvm.Update(changedRows);
        Check("1.0.1 Order progress: an order that did not change keeps its card (only the changed one is new)", ReferenceEquals(pvm.Items.First(x => x.Id == "p10"), keep)
              && !ReferenceEquals(pvm.Items.First(x => x.Id == "p20").Row, rows[20]) && pvm.Items.Count == 300, pvm.Items.Count.ToString());
        pvm.ViewMode = "medium";
        int cards = pvm.Items.Count; bool more = pvm.HasMoreCards;
        pvm.ShowMoreCards();
        int cards2 = pvm.Items.Count;
        pvm.ViewMode = "list";
        Check($"1.0.1 Order progress: picture cards are drawn {ProgressViewModel.CardPage} at a time (more as you scroll); the list has them all",
              cards == ProgressViewModel.CardPage && more && cards2 == ProgressViewModel.CardPage * 2 && pvm.Items.Count == 300, $"{cards} → {cards2}, list {pvm.Items.Count}");
        AppSession.SignOut();
    }

    // ------------------------------------------------------------------ small things
    private static void V101Small()
    {
        Check("1.0.1 company server: a ping gives up after 5 s and reading a file after 45 s (not 5 minutes)",
              Cloud.CompanyServer.LimitFor(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "api/ping")) == TimeSpan.FromSeconds(5)
              && Cloud.CompanyServer.LimitFor(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "api/files/a/b")) == TimeSpan.FromSeconds(45)
              && Cloud.CompanyServer.LimitFor(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Put, "api/files/a/b")) == TimeSpan.FromMinutes(5), "");
        var report = StartupTrace.Report();
        Check("1.0.1 start-up report: stages with times", report.Contains("start-up report") && report.Contains("at (s)"), report.Split('\n').FirstOrDefault() ?? "");

        // a section that is shown and hidden quickly is never left half-faded
        var g = new Grid { Width = 200, Height = 100, Background = Brushes.Gray };
        var w = TestWindow(g, 240, 140);
        try
        {
            Motion.Enter(g);
            bool animating = g.HasAnimatedProperties;
            Motion.Leave(g);
            Check("1.0.1 sections: switching away stops the entrance and leaves the section fully drawn (no mixed texts)",
                  !g.HasAnimatedProperties && g.Opacity == 1 && (Motion.Off || animating), $"opacity {g.Opacity}");
        }
        finally { w.Close(); }
        Check("1.0.1 Admin: no Customers tab (customers are managed in Customers)", typeof(AdminViewModel).GetProperty("TabCustomers") == null, "");
        Check("1.0.1 day / night: the snapshot fade for everyone (no wave setting left)", typeof(UiPrefs).GetProperty("ThemeWave") == null && ThemeRipple.FadeMs <= 300, "");

        AppSession.SignedIn(new Profile { Id = "v101-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        var pw = new Views.ProfileWindow("Admin", () => { }) { ShowActivated = false, ShowInTaskbar = false, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual };
        pw.Show(); Pump();
        try
        {
            pw.ShowPage("look"); Pump();
            var t = Texts(pw);
            Check("1.0.1 profile → Appearance: no Dark mode and no day / night switch options (the sun / moon button does it)",
                  !t.Contains("Dark mode") && !t.Contains("Wave instead of the fade") && t.Contains("ACCENT COLOUR"), string.Join(" | ", t.Take(16)));
            pw.ShowPage("about"); Pump();
            Check("1.0.1 profile → About: the last start-up time", Texts(pw).Any(x => x.StartsWith("Last start") || x.StartsWith("Start-up is")), "");
        }
        finally { pw.Close(); AppSession.SignOut(); }
    }

    // ------------------------------------------------------------------ the year calendar
    private static void V101Calendar()
    {
        AppSession.SignedIn(new Profile { Id = "v101-adm", DisplayName = "Neilee", Department = "admin", IsAdmin = true, Active = true });
        foreach (var dark in new[] { true, false })
        {
            ShellTheme.Apply(dark); Pump();
            var main = new Views.MainWindow { Left = -4000, Top = -4000, Width = 1440, Height = 900, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            main.Show(); Pump(); Pump();
            var mvm = (MainViewModel)main.DataContext;
            try
            {
                var yearButton = FindAll<Button>(main).FirstOrDefault(b => b.Name == "YearButton" && IsShown(b));
                Check($"1.0.1 Home calendar ({(dark ? "night" : "day")}): the calendar icon opens the year calendar", yearButton != null, "");
                var home = FindAll<Views.HomeView>(main).FirstOrDefault(IsShown);
                if (home != null) UiShot(home, "v101_home_" + (dark ? "night" : "day"));
                var v = Views.YearCalendarView.Show(main, 2027)!;
                Pump(); Pump();
                Check($"1.0.1 year calendar ({(dark ? "night" : "day")}): 12 months, 365 days, holidays and moon phases for 2027, a close button",
                      v.Year == 2027 && v.DayCells == 365 && Views.YearCalendarView.HolidayOn(new DateTime(2027, 4, 14)) == "Sinhala and Tamil New Year's Day"
                      && FindAll<Button>(v).Any(b => b.Name == "CloseButton") && Texts(v).Any(x => x.Contains("Full Moon")), $"{v.DayCells} days");
                v.Select(new DateTime(2027, 2, 4)); Pump();
                v.OpenModal(new DateTime(2027, 2, 4), null); Pump();
                bool saved = v.SaveModal("Power cut - factory closed", 0, "8 am to 5 pm, all sections");
                Pump();
                Check($"1.0.1 year calendar ({(dark ? "night" : "day")}): a note is added to a day, kept on this PC, and shown under the day",
                      saved && v.Notes.Any(n => n.Title == "Power cut - factory closed" && n.Date == "2027-02-04") && Views.CalendarNotes.Load().Count >= 1
                      && Texts(v).Any(x => x == "Power cut - factory closed") && Texts(v).Any(x => x.Contains("National Day")), "");
                var bad = ContrastIssues(v);
                Check($"1.0.1 year calendar readable ({(dark ? "night" : "day")})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(v, "v101_year_calendar_" + (dark ? "night" : "day"));
                v.OpenModal(new DateTime(2027, 3, 1), null); Pump();
                UiShot(v, "v101_year_calendar_note_" + (dark ? "night" : "day"));
                v.CloseModal();
                v.Close();
                for (int i = 0; i < 20 && ((Grid)main.Content).Children.OfType<Views.YearCalendarView>().Any(); i++) { Pump(); System.Threading.Thread.Sleep(15); }
                Check("1.0.1 year calendar: closes back to the app", !((Grid)main.Content).Children.OfType<Views.YearCalendarView>().Any(), "");
                File.Delete(Views.CalendarNotes.TestFile!);
            }
            finally { mvm.Stop(); main.Close(); }
        }
        ShellTheme.Apply(false); AppSession.SignOut();
    }
}
