using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Approve an order: confirms and picks its production workflow (preset by the order type).</summary>
public partial class ApproveWindow : Window
{
    private ApproveWindow(OrderViewModel o)
    {
        InitializeComponent();
        TitleText.Text = $"Approve order #{o.OrderNumber.Trim()}?";
        var list = Workflow.Workflows.Where(w => w.Active).ToList();
        WorkflowCombo.ItemsSource = list;
        WorkflowCombo.SelectedItem = Workflow.ForOrderType(o.Type.Id) is { } def && list.Contains(def) ? def : list.FirstOrDefault();
        if (list.Count == 0)
        {
            WorkflowCombo.IsEnabled = false;
            StagesText.Text = string.Join("  →  ", Workflow.Stages.Select(s => s.Name));
            FinalText.Text = "All production stages (no workflows set up).";
        }
    }

    /// <summary>Returns the chosen workflow key ("" = default), or null when cancelled.</summary>
    public static string? Ask(Window? owner, OrderViewModel o)
    {
        var w = new ApproveWindow(o);
        if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (w.ShowDialog() != true) return null;
        return (w.WorkflowCombo.SelectedItem as WorkflowDef)?.Key ?? "";
    }

    private void OnWorkflowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorkflowCombo.SelectedItem is not WorkflowDef wf) return;
        StagesText.Text = string.Join("  →  ", wf.Stages.Select(Workflow.NameOf));
        FinalText.Text = !string.IsNullOrEmpty(wf.CompleteWithStage)
            ? $"The order is completed when {Workflow.NameOf(wf.CompleteWithStage)} marks it done (that is its final approval)."
            : "The order is completed by the final approval (anyone the Admin gave the Final Approval permission).";
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
