using System.Windows;
using System.Windows.Controls;
using NexOrderDesk.Cloud;
using NexOrderDesk.ViewModels;
namespace NexOrderDesk.Views;

/// <summary>Approve an order: confirms and picks its production workflow (preset by the order type).</summary>
public partial class ApproveWindow : Window
{
    private readonly List<string> _methods;

    private ApproveWindow(OrderViewModel o)
    {
        _methods = o.PrintMethods.Where(m => m.IsSelected).Select(m => m.Name).ToList();
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        TitleText.Text = $"Approve order #{o.OrderNumber.Trim()}?";
        var list = Workflow.Workflows.Where(w => w.Active).ToList();
        WorkflowCombo.ItemsSource = list;
        WorkflowCombo.SelectedItem = Workflow.ForOrderType(o.Type.Id) is { } def && list.Contains(def) ? def : list.FirstOrDefault();
        if (list.Count == 0)
        {
            WorkflowCombo.IsEnabled = false;
            StagesText.Text = string.Join("  →  ", Workflow.StagesFor(null, _methods).Select(Workflow.NameOf));
            FinalText.Text = Workflow.KindText(Workflow.KindOf(_methods)) + " (no workflows set up).";
        }
    }

    /// <summary>Returns the chosen workflow key ("" = default) and the stages of this order (from its printing method), or null when cancelled.</summary>
    public static (string Key, List<string> Stages)? Ask(Window? owner, OrderViewModel o)
    {
        var w = new ApproveWindow(o);
        if (owner != null && owner.IsVisible) w.Owner = owner; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (w.ShowDialog() != true) return null;
        var wf = w.WorkflowCombo.SelectedItem as WorkflowDef;
        return (wf?.Key ?? "", Workflow.StagesFor(wf, w._methods));
    }

    private void OnWorkflowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorkflowCombo.SelectedItem is not WorkflowDef wf) return;
        // v0.3: the printing method decides which sections the order goes through
        var stages = Workflow.StagesFor(wf, _methods);
        var kind = Workflow.KindOf(_methods);
        StagesText.Text = string.Join("  →  ", stages.Select(Workflow.NameOf));
        var method = _methods.Count > 0 ? "Printing method: " + string.Join(", ", _methods) + " - " : "";
        FinalText.Text = method + Workflow.KindText(kind) + ".  " +
            (!string.IsNullOrEmpty(wf.CompleteWithStage) && stages.Contains(wf.CompleteWithStage)
                ? $"The order is completed when {Workflow.NameOf(wf.CompleteWithStage)} marks it done (that is its final approval)."
                : "The order is completed by the final approval (anyone the Admin gave the Final Approval permission).")
            + (stages.Contains(Workflow.InEmbroidery) ? "  Embroidery is done outside: In Embroidery comes after Fabric & Cutting, then the Sewing Line." : "");
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
