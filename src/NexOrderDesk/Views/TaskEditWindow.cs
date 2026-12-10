using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>
/// v0.6.12 New task / Edit task: title, details, priority, category, who does it, the section, an order, the due date,
/// the column it starts in and whether a manager approves it. Built in code in the app's look (day and night).
/// </summary>
public sealed class TaskEditWindow : Window
{
    /// <summary>A choice in a drop-down (the styled combo shows ToString).</summary>
    internal sealed record Choice(string Key, string Name) { public override string ToString() => Name; }

    private readonly TasksViewModel _vm;
    private bool _modal;
    private readonly TaskItem? _editing;
    internal readonly TextBox TitleBox, BodyBox, OrderBox;
    internal readonly ComboBox CategoryBox, PersonBox, SectionBox, ColumnBox;
    internal readonly DatePicker DueBox;
    internal readonly CheckBox ApprovalBox;
    private readonly List<RadioButton> _priorities = new();
    private readonly TextBlock _error = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    internal readonly Button SaveButton;

    private TaskEditWindow(TasksViewModel vm, TaskItem? editing)
    {
        _vm = vm; _editing = editing;
        var r = editing?.Row;
        Title = editing == null ? "New task" : "Edit task";
        Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "ShellPanel");
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        var head = new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.Bold };
        head.SetResourceReference(TextBlock.ForegroundProperty, "ShellText");
        root.Children.Add(head);
        var sub = new TextBlock { Text = editing == null ? "It appears on the board for the people and the section you choose." : "Changes are saved in the task's history.",
                                  FontSize = 11.5, Margin = new Thickness(0, 2, 0, 14), TextWrapping = TextWrapping.Wrap };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        root.Children.Add(sub);

        TitleBox = new TextBox { Text = r?.Title ?? "", MaxLength = 200, Height = 32 };
        TitleBox.SetResourceReference(StyleProperty, "ShellTextBox");
        AutomationName(TitleBox, "Task title");
        root.Children.Add(Field("Task", TitleBox));

        BodyBox = new TextBox { Text = r?.Body ?? "", MaxLength = 2000, Height = 70 };
        BodyBox.SetResourceReference(StyleProperty, "ShellMultiBox");
        AutomationName(BodyBox, "Details");
        root.Children.Add(Field("Details (optional)", BodyBox));

        // priority: four segments
        var seg = new UniformGrid { Rows = 1 };
        foreach (var p in TasksViewModel.Priorities.Reverse())
        {
            var rb = new RadioButton { Content = TasksViewModel.PriorityName(p), Tag = p, GroupName = "TaskPriority" + GetHashCode(), Height = 28,
                                       IsChecked = (r?.Priority ?? "medium") == p };
            rb.SetResourceReference(StyleProperty, "SegButton");
            AutomationName(rb, "Priority " + TasksViewModel.PriorityName(p));
            _priorities.Add(rb); seg.Children.Add(rb);
        }
        var segBorder = new Border { Child = seg };
        segBorder.SetResourceReference(StyleProperty, "SegGroup");
        root.Children.Add(Field("Priority", segBorder));

        CategoryBox = new ComboBox { IsEditable = true, Height = 30, Text = r?.Category ?? "" };
        CategoryBox.SetResourceReference(StyleProperty, "ShellCombo");
        foreach (var c in vm.Categories.OrderBy(c => c)) CategoryBox.Items.Add(c);
        CategoryBox.Text = r?.Category ?? "";
        AutomationName(CategoryBox, "Category");

        PersonBox = new ComboBox { Height = 30, SelectedValuePath = "Key" };
        PersonBox.SetResourceReference(StyleProperty, "ShellCombo");
        PersonBox.Items.Add(new Choice("", "Nobody yet"));
        foreach (var p in vm.People) PersonBox.Items.Add(new Choice(p.Id, p.DisplayName));
        PersonBox.SelectedValue = r?.AssignedTo ?? "";
        if (PersonBox.SelectedIndex < 0) PersonBox.SelectedIndex = 0;
        AutomationName(PersonBox, "Assigned to");
        root.Children.Add(Pair(Field("Category", CategoryBox), Field("Assigned to", PersonBox)));

        SectionBox = new ComboBox { Height = 30, SelectedValuePath = "Key" };
        SectionBox.SetResourceReference(StyleProperty, "ShellCombo");
        foreach (var t in vm.Targets.Count > 0 ? vm.Targets.ToList() : new List<KeyValuePair<string, string>> { new("", "Everyone") }) SectionBox.Items.Add(new Choice(t.Key, t.Value));
        SectionBox.SelectedValue = r?.ToDepartment ?? "";
        if (SectionBox.SelectedIndex < 0) SectionBox.SelectedIndex = 0;
        AutomationName(SectionBox, "Section");

        OrderBox = new TextBox { Text = r?.OrderNumber ?? "", MaxLength = 40, Height = 30 };
        OrderBox.SetResourceReference(StyleProperty, "ShellTextBox");
        AutomationName(OrderBox, "Order number");
        root.Children.Add(Pair(Field("Section", SectionBox), Field("Order no. (optional)", OrderBox)));

        DueBox = new DatePicker { SelectedDate = r?.DueDate, Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
        DueBox.SetResourceReference(StyleProperty, "ShellDate");
        AutomationName(DueBox, "Due date");
        ColumnBox = new ComboBox { Height = 30, SelectedValuePath = "Key", IsEnabled = editing == null };
        ColumnBox.SetResourceReference(StyleProperty, "ShellCombo");
        foreach (var s in TasksViewModel.Statuses) ColumnBox.Items.Add(new Choice(s, TasksViewModel.ColumnName(s)));
        ColumnBox.SelectedValue = r?.Status ?? "todo";
        AutomationName(ColumnBox, "Column");
        root.Children.Add(Pair(Field("Due", DueBox), Field(editing == null ? "Starts in" : "Column (drag the card to move it)", ColumnBox)));

        ApprovalBox = new CheckBox { Content = "A manager approves it (Checking → Done)", IsChecked = r?.NeedsApproval ?? false, Margin = new Thickness(0, 2, 0, 0) };
        ApprovalBox.SetResourceReference(StyleProperty, "ShellCheck");
        root.Children.Add(ApprovalBox);

        _error.SetResourceReference(TextBlock.ForegroundProperty, "ShellRed");
        root.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, Height = 32, IsCancel = true };
        cancel.SetResourceReference(StyleProperty, "ShellButton");
        SaveButton = new Button { Content = editing == null ? "Create task" : "Save", MinWidth = 120, Height = 32, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        SaveButton.SetResourceReference(StyleProperty, "BrandButton");
        SaveButton.Click += async (_, _) => await SaveAsync();
        buttons.Children.Add(cancel); buttons.Children.Add(SaveButton);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => { TitleBox.Focus(); TitleBox.SelectAll(); };
    }

    private static void AutomationName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);

    private static FrameworkElement Field(string label, FrameworkElement input)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var l = new TextBlock { Text = label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
        l.SetResourceReference(TextBlock.ForegroundProperty, "ShellMuted");
        sp.Children.Add(l); sp.Children.Add(input);
        return sp;
    }

    private static FrameworkElement Pair(FrameworkElement a, FrameworkElement b)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 2);
        g.Children.Add(a); g.Children.Add(b);
        return g;
    }

    internal TaskDraft Draft() => new(
        TitleBox.Text, BodyBox.Text, CategoryBox.Text ?? "",
        _priorities.FirstOrDefault(p => p.IsChecked == true)?.Tag as string ?? "medium",
        PersonBox.SelectedValue is string id && id.Length > 0 ? id : null,
        SectionBox.SelectedValue as string ?? "",
        OrderBox.Text, DueBox.SelectedDate, ApprovalBox.IsChecked == true,
        ColumnBox.SelectedValue as string ?? "todo");

    internal async Task<bool> SaveAsync()
    {
        _error.Text = "";
        SaveButton.IsEnabled = false;
        try
        {
            var msg = await _vm.SaveAsync(_editing, Draft());
            if (msg != null) { _error.Text = msg; return false; }
            if (_modal) DialogResult = true; else if (IsVisible) Close();
            return true;
        }
        finally { SaveButton.IsEnabled = true; }
    }

    /// <summary>For the self-test: the window without showing it modally.</summary>
    internal static TaskEditWindow ForTest(TasksViewModel vm, TaskItem? editing) => new(vm, editing);

    public static bool Show(Window? owner, TasksViewModel vm, TaskItem? editing)
        => new TaskEditWindow(vm, editing) { Owner = owner, _modal = true }.ShowDialog() == true;
}
