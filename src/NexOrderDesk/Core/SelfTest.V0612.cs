using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.Services;
using NexOrderDesk.ViewModels;
using NexOrderDesk.Views;
namespace NexOrderDesk.Core;

public static partial class SelfTest
{
    /// <summary>
    /// v0.6.12 Tasks board: four columns, filters, moving cards (asked first, Undo), order inside a column, approval,
    /// permissions, list sorting, export, New task window, details with comments, day and night pictures.
    /// </summary>
    private static void PromoV0612()
    {
        var prefs = UiPrefs.Instance;
        var before = (prefs.TasksView, prefs.TasksSort, prefs.TasksConfirmMoves);
        var asked = new List<string>();
        bool answer = true;
        TasksViewModel.TestConfirm = q => { asked.Add(q); return answer; };
        Window? w = null;
        try
        {
            AppSession.SignedIn(new Profile { Id = "v0612-emp", DisplayName = "Kasun Perera", Department = "printing", Active = true });
            var vm = new TasksViewModel { TestOffline = true };
            vm.People.Add(new TaskPerson { Id = "v0612-emp", DisplayName = "Kasun Perera", Department = "printing" });
            vm.People.Add(new TaskPerson { Id = "v0612-des", DisplayName = "Isuru Silva", Department = "design" });
            vm.Targets.Add(new("", "Everyone")); vm.Targets.Add(new("printing", "Printing")); vm.Targets.Add(new("design", "Design"));
            var now = DateTimeOffset.Now;
            TaskRow T(string id, string title, string status, double pos, string priority = "medium", string cat = "", string? to = "printing", string? assigned = null,
                      bool approval = false, int dueDays = 99, string by = "v0612-boss") => new()
            {
                Id = id, Title = title, Status = status, Position = pos, Priority = priority, Category = cat, ToDepartment = to,
                AssignedTo = assigned, AssignedName = assigned == "v0612-emp" ? "Kasun Perera" : assigned == "v0612-des" ? "Isuru Silva" : "",
                NeedsApproval = approval, CreatedBy = by, CreatedByName = "Boss", CreatedAt = now.AddMinutes(-pos), UpdatedAt = now,
                DueDateText = dueDays == 99 ? null : DateTime.Today.AddDays(dueDays).ToString("yyyy-MM-dd"), OrderNumber = id == "t1" ? "1288" : "",
            };
            vm.SetRows(new[]
            {
                T("t1", "Print the club jerseys first", "todo", 1, "urgent", "Printing", assigned: "v0612-emp", dueDays: -1),
                T("t2", "Check the colours of #1290", "todo", 2, "high", "Design", to: "design", assigned: "v0612-des"),
                T("t3", "Order more transfer paper", "in_progress", 1, "low", "Admin"),
                T("t4", "Press the caps", "checking", 1, "medium", "Production", assigned: "v0612-emp", approval: true),
                T("t5", "Clean the heat press", "done", 1, "low", "Production"),
                T("t6", "Call the customer about sizes", "todo", 3, "medium", "Customer", to: null, dueDays: 0),
            });
            string Col(string k) => string.Join(",", vm.ColumnOf(k).Items.Select(t => t.Id));
            Check("v0.6.12 tasks: four columns, cards in their order", vm.Columns.Length == 4 && Col("todo") == "t1,t2,t6" && Col("in_progress") == "t3" && Col("checking") == "t4" && Col("done") == "t5",
                  $"{Col("todo")} | {Col("in_progress")} | {Col("checking")} | {Col("done")}");
            Check("v0.6.12 tasks: dashboard numbers", vm.TotalCount == 6 && vm.InProgressCount == 1 && vm.CheckingCount == 1 && vm.OverdueCount == 1 && vm.MyCount == 2,
                  $"{vm.TotalCount} {vm.InProgressCount} {vm.CheckingCount} {vm.OverdueCount} {vm.MyCount}");

            // filters
            vm.Search = "jerseys";
            Check("v0.6.12 tasks: search", vm.Items.Count == 1 && Col("todo") == "t1", Col("todo"));
            vm.Search = "#1288";
            Check("v0.6.12 tasks: search by order number", vm.Items.Count == 1, $"{vm.Items.Count}");
            vm.Search = ""; vm.Category = "Production";
            Check("v0.6.12 tasks: category filter", vm.Items.Select(t => t.Id).OrderBy(x => x).SequenceEqual(new[] { "t4", "t5" }), string.Join(",", vm.Items.Select(t => t.Id)));
            vm.Category = ""; vm.Priority = "low";
            Check("v0.6.12 tasks: priority filter", vm.Items.Count == 2 && vm.Items.All(t => t.Row.Priority == "low"), "");
            vm.Priority = ""; vm.AssignedToMe = true;
            Check("v0.6.12 tasks: assigned to me", vm.Items.Select(t => t.Id).OrderBy(x => x).SequenceEqual(new[] { "t1", "t4" }) && vm.HasFilters, string.Join(",", vm.Items.Select(t => t.Id)));
            vm.ClearFiltersCommand.Execute(null);
            Check("v0.6.12 tasks: clear filters", vm.Items.Count == 6 && !vm.HasFilters, "");

            // permissions
            var t2 = vm.All.First(t => t.Id == "t2");
            var t1 = vm.All.First(t => t.Id == "t1");
            Check("v0.6.12 tasks: a task for another section cannot be moved by an employee", !t2.CanMove && t1.CanMove && !t1.CanEdit, "");
            Check("v0.6.12 tasks: the move is refused for another section", !vm.MoveAsync(t2, "in_progress", null).GetAwaiter().GetResult() && t2.Status == "todo", vm.Status);

            // move: asked first; "no" keeps it
            vm.ConfirmMoves = true; answer = false; asked.Clear();
            bool moved = vm.MoveAsync(t1, "in_progress", 0).GetAwaiter().GetResult();
            Check("v0.6.12 tasks: moving asks first, No keeps the card", !moved && asked.Count == 1 && asked[0].Contains("To-do") && asked[0].Contains("In Progress") && t1.Status == "todo", string.Join(" | ", asked));
            answer = true;
            moved = vm.MoveAsync(t1, "in_progress", 1).GetAwaiter().GetResult();
            Check("v0.6.12 tasks: Yes moves it to the place it was dropped", moved && t1.Status == "in_progress" && Col("in_progress") == "t3,t1" && Col("todo") == "t2,t6", $"{Col("in_progress")} / {Col("todo")}");
            Check("v0.6.12 tasks: Undo offered after a move", vm.HasUndo && vm.UndoText.Contains("In Progress"), vm.UndoText);
            vm.UndoCommand.Execute(null); Pump();
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && t1.Status != "todo") Pump();
            Check("v0.6.12 tasks: Undo puts it back where it was", t1.Status == "todo" && Col("todo") == "t1,t2,t6" && !vm.HasUndo, Col("todo"));
            // inside a column: no question
            asked.Clear();
            vm.MoveAsync(t1, "todo", 3).GetAwaiter().GetResult();
            Check("v0.6.12 tasks: reordering inside a column (no question)", Col("todo") == "t2,t6,t1" && asked.Count == 0, Col("todo"));

            // approval
            var t4 = vm.All.First(t => t.Id == "t4");
            Check("v0.6.12 tasks: approval - an employee cannot move it to Done", t4.WaitsForApproval && !t4.CanApprove && !vm.MoveAsync(t4, "done", null).GetAwaiter().GetResult() && t4.Status == "checking", vm.Status);
            AppSession.SignedIn(new Profile { Id = "v0612-boss", DisplayName = "Boss", Department = "printing", IsSectionLeader = true, Active = true });
            vm.Rebuild();
            Check("v0.6.12 tasks: a manager sees Approve", t4.CanApprove && t2.CanMove && t1.CanEdit, "");
            vm.ApproveCommand.Execute(t4);
            deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && t4.Status != "done") Pump();
            Check("v0.6.12 tasks: Approve moves it to Done (no question)", t4.Status == "done" && t4.IsDone, t4.Status);

            // list sorting
            vm.ViewMode = "list";
            vm.SortKey = "title";
            var titles = vm.Items.Select(t => t.Row.Title).ToList();
            Check("v0.6.12 tasks list: sort by title", titles.SequenceEqual(titles.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)), string.Join(" | ", titles));
            vm.SortDescending = true;
            titles = vm.Items.Select(t => t.Row.Title).ToList();
            Check("v0.6.12 tasks list: reverse", titles.SequenceEqual(titles.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase)), "");
            vm.SortKey = "priority";
            Check("v0.6.12 tasks list: priority first", vm.Items.First().Row.Priority == "urgent" && UiPrefs.Instance.TasksSort == "priority", vm.Items.First().Row.Priority);

            // export
            var csv = vm.ExportCsv();
            Check("v0.6.12 tasks: export (CSV for Excel)", csv.StartsWith("Title,Column,Priority") && csv.Contains("\"Print the club jerseys first\"") && csv.Split('\n').Length >= 7, csv.Split('\n')[0]);

            // New task window
            var edit = TaskEditWindow.ForTest(vm, null);
            edit.Left = -4000; edit.Top = -4000; edit.ShowInTaskbar = false; edit.ShowActivated = false; edit.WindowStartupLocation = WindowStartupLocation.Manual;
            edit.Show(); Pump();
            edit.TitleBox.Text = "Deliver #1295 to Kandy";
            edit.CategoryBox.Text = "Delivery";
            edit.PersonBox.SelectedValue = "v0612-des";
            edit.ApprovalBox.IsChecked = true;
            edit.ColumnBox.SelectedValue = "in_progress";
            Check("v0.6.12 new task window: readable, no blank icons", ContrastIssues((FrameworkElement)edit.Content).Count == 0 && BlankIcons((FrameworkElement)edit.Content).Count == 0,
                  string.Join(" | ", ContrastIssues((FrameworkElement)edit.Content).Take(4)));
            UiShot((FrameworkElement)edit.Content, "tasks_new_window");
            Check("v0.6.12 new task window: drop-downs show names", edit.PersonBox.SelectedItem?.ToString() == "Isuru Silva" && edit.ColumnBox.SelectedItem?.ToString() == "In Progress" && edit.SectionBox.SelectedItem?.ToString() == "Everyone", $"{edit.PersonBox.SelectedItem} / {edit.ColumnBox.SelectedItem}");
            bool saved = edit.SaveAsync().GetAwaiter().GetResult();
            Check("v0.6.12 new task window closes after saving", !edit.IsVisible, "");
            if (edit.IsVisible) edit.Close();
            var added = vm.All.FirstOrDefault(t => t.Row.Title == "Deliver #1295 to Kandy");
            Check("v0.6.12 new task: saved on top of its column with the person and approval",
                  saved && added != null && added.Status == "in_progress" && vm.ColumnOf("in_progress").Items.First() == added && added.Row.AssignedName == "Isuru Silva"
                  && added.Row.NeedsApproval && added.Row.Category == "Delivery" && vm.Categories.Contains("Delivery"), added?.Row.AssignedName ?? "-");
            var empty = TaskEditWindow.ForTest(vm, null);
            Check("v0.6.12 new task: a title is needed", !empty.SaveAsync().GetAwaiter().GetResult(), "");
            empty.Close();

            // details: comments
            vm.Selected = added;
            vm.NewComment = "Van leaves at 2 pm";
            vm.AddCommentCommand.Execute(null);
            deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && vm.Activity.Count == 0) Pump();
            Check("v0.6.12 task details: a comment is added", vm.Activity.Any(a => a.IsComment && a.Text == "Van leaves at 2 pm") && added!.Row.CommentCount == 1 && vm.NewComment == "", "");
            Check("v0.6.12 task history wording", new TaskActivityItem(new TaskActivityRow { Kind = "moved", FromStatus = "todo", ToStatus = "checking" }).Text == "moved it To-do → Checking"
                  && new TaskActivityItem(new TaskActivityRow { Kind = "approved" }).Text.Contains("approved"), "");

            // the view, night and day
            foreach (var dark in new[] { false, true })
            {
                ShellTheme.Apply(dark); Pump();
                var tag = dark ? "night" : "day";
                vm.ViewMode = "board"; vm.Selected = null;
                var view = new TasksView { DataContext = vm };
                w = TestWindow(view, 1360, 820);
                var columns = FindAll<Border>(view).Where(b => IsShown(b) && b.Tag is TaskColumn).ToList();
                var cards = FindAll<Border>(view).Where(b => IsShown(b) && b.Tag is TaskItem).ToList();
                Check($"v0.6.12 tasks board ({tag}): four columns side by side with their cards", columns.Count == 4 && cards.Count == vm.Items.Count
                      && columns.Select(c => c.TranslatePoint(new Point(), view).X).Distinct().Count() == 4, $"{columns.Count} columns, {cards.Count} cards");
                var texts = Texts(view);
                Check($"v0.6.12 tasks board ({tag}): column names and New task", new[] { "To-do", "In Progress", "Checking", "Done", "New task", "Export" }.All(texts.Contains), string.Join(" | ", texts.Take(30)));
                var bad = ContrastIssues(view);
                Check($"v0.6.12 tasks board readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                var blank = BlankIcons(view);
                Check($"v0.6.12 tasks board ({tag}): no blank icon boxes", blank.Count == 0, string.Join(" | ", blank.Take(6)));
                UiShot(view, "tasks_board_" + tag);
                vm.Selected = added; Pump(); Pump();
                var details = Find<Border>(view, "Details");
                Check($"v0.6.12 task details ({tag}): panel with fields, Move to, Edit and the comment", details != null && IsShown(details)
                      && Texts(details!).Contains("Van leaves at 2 pm") && Texts(details!).Contains("Move to") && Texts(details!).Contains("Isuru Silva"), string.Join(" | ", details == null ? new List<string>() : Texts(details).Take(20)));
                bad = ContrastIssues(view);
                Check($"v0.6.12 task details readable ({tag})", bad.Count == 0, string.Join(" | ", bad.Take(6)));
                UiShot(view, "tasks_details_" + tag);
                vm.Selected = null; vm.ViewMode = "list"; Pump();
                Check($"v0.6.12 tasks list ({tag}): one row per task", FindAll<Button>(view).Count(b => IsShown(b) && b.Tag is TaskItem) == vm.Items.Count && !IsShown(Find<ItemsControl>(view, "Board")), "");
                UiShot(view, "tasks_list_" + tag);
                w.Close(); w = null;
            }
            vm.ViewMode = "board";
        }
        catch (Exception ex) { Fail("v0.6.12 tasks: " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault()); }
        finally
        {
            w?.Close();
            TasksViewModel.TestConfirm = null;
            (prefs.TasksView, prefs.TasksSort, prefs.TasksConfirmMoves) = before;
            try { prefs.Save(); } catch { }
            try { AppSession.SignOut(); } catch { }
            ShellTheme.Apply(true); Pump();
        }
    }
}
