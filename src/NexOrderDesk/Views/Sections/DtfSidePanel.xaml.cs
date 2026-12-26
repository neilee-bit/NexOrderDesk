using System.Windows;
using System.Windows.Controls;
namespace NexOrderDesk.Views.Sections;

/// <summary>1.0.1 the DTF sheet's side column (Material, Qty, Special note). 1.0.2 NoteOnly: just the Special note (Flags sheets).</summary>
public partial class DtfSidePanel : UserControl
{
    public static readonly DependencyProperty NoteOnlyProperty = DependencyProperty.Register(nameof(NoteOnly), typeof(bool), typeof(DtfSidePanel),
        new PropertyMetadata(false, (d, _) => ((DtfSidePanel)d).ApplyNoteOnly()));

    public bool NoteOnly { get => (bool)GetValue(NoteOnlyProperty); set => SetValue(NoteOnlyProperty, value); }

    public DtfSidePanel() { InitializeComponent(); }

    private void OnFill(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.OrderViewModel vm) vm.FillSideFromWorkspace();
    }

    private void ApplyNoteOnly()
    {
        if (!NoteOnly) return;
        MaterialRow.Visibility = Visibility.Collapsed;
        QtyRow.Visibility = Visibility.Collapsed;
        Grid.SetRow(NoteRow, 0); Grid.SetRowSpan(NoteRow, 3);
    }
}
