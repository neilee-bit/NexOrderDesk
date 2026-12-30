using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views.Sections;

/// <summary>1.0.1 the DTF sheet's side column (Material, Qty, Special note). 1.0.2 NoteOnly: just the Special note (Flags sheets).
/// 1.0.4 the Special note keeps formatting: bold, highlight, red / blue / black (buttons on its right while editing).</summary>
public partial class DtfSidePanel : UserControl
{
    public static readonly DependencyProperty NoteOnlyProperty = DependencyProperty.Register(nameof(NoteOnly), typeof(bool), typeof(DtfSidePanel),
        new PropertyMetadata(false, (d, _) => ((DtfSidePanel)d).ApplyNoteOnly()));

    public bool NoteOnly { get => (bool)GetValue(NoteOnlyProperty); set => SetValue(NoteOnlyProperty, value); }

    private ViewModels.OrderViewModel? _vm;
    private bool _filling, _writing;

    public DtfSidePanel()
    {
        InitializeComponent();
        NoteBox.Document = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI") };
        NoteBox.TextChanged += (_, _) => WriteBack();
        DataObject.AddPastingHandler(NoteBox, OnPaste);
        DataContextChanged += (_, e) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVm;
            _vm = e.NewValue as ViewModels.OrderViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVm;
            FillNote();
        };
        Unloaded += (_, _) => { if (_vm != null) _vm.PropertyChanged -= OnVm; };
        Loaded += (_, _) => { if (_vm != null) { _vm.PropertyChanged -= OnVm; _vm.PropertyChanged += OnVm; FillNote(); } };
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        if (_writing) return;
        if (e.PropertyName is nameof(ViewModels.OrderViewModel.SpecialNote) or nameof(ViewModels.OrderViewModel.SpecialNoteFmt)) FillNote();
    }

    /// <summary>The note from the order (its styles when they still match the text, else plain red).</summary>
    private void FillNote()
    {
        if (_vm == null) return;
        var current = new TextRange(NoteBox.Document.ContentStart, NoteBox.Document.ContentEnd).Text.TrimEnd('\r', '\n');
        if (current.Trim() == _vm.SpecialNote.Trim() && RichNote.Write(RichNote.Read(NoteBox.Document)) == _vm.SpecialNoteFmt) return;
        _filling = true;
        try { RichNote.Fill(NoteBox.Document, _vm.SpecialNoteFmt, _vm.SpecialNote); }
        finally { _filling = false; }
    }

    /// <summary>Typing / formatting: the plain text and the styles go back to the order.</summary>
    private void WriteBack()
    {
        if (_filling || _vm == null || !_vm.IsEditable) return;
        var pieces = RichNote.Read(NoteBox.Document);
        _writing = true;
        try
        {
            _vm.SpecialNoteFmt = RichNote.HasStyle(pieces) ? RichNote.Write(pieces) : "";
            _vm.SpecialNote = RichNote.PlainOf(pieces);
        }
        finally { _writing = false; }
    }

    /// <summary>Pasted text comes in as plain text (in the current style), never with outside formatting.</summary>
    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText) && e.DataObject.GetData(DataFormats.UnicodeText) is string text)
        {
            var d = new DataObject(); d.SetData(DataFormats.UnicodeText, text);
            e.DataObject = d;
        }
        else e.CancelCommand();
    }

    // ---------------------------------------------------------------- the formatting buttons (they never take the focus)
    private void Apply(DependencyProperty p, object? value)
    {
        if (_vm is not { IsEditable: true }) return;
        var sel = NoteBox.Selection;
        if (sel.IsEmpty) { NoteBox.Focus(); return; }
        sel.ApplyPropertyValue(p, value);
        WriteBack();
        NoteBox.Focus();
    }

    internal void OnBold(object? sender, RoutedEventArgs? e)
    {
        var w = NoteBox.Selection.GetPropertyValue(TextElement.FontWeightProperty);
        Apply(TextElement.FontWeightProperty, w is FontWeight fw && fw.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight() ? FontWeights.SemiBold : FontWeights.Bold);
    }

    internal void OnMark(object? sender, RoutedEventArgs? e)
    {
        var b = NoteBox.Selection.GetPropertyValue(TextElement.BackgroundProperty);
        Apply(TextElement.BackgroundProperty, b is SolidColorBrush { Color.A: > 0 } ? null : new SolidColorBrush(RichNote.Marker));
    }

    internal void OnRed(object? sender, RoutedEventArgs? e) => Apply(TextElement.ForegroundProperty, new SolidColorBrush(RichNote.Red));
    internal void OnBlue(object? sender, RoutedEventArgs? e) => Apply(TextElement.ForegroundProperty, new SolidColorBrush(RichNote.Blue));
    internal void OnBlack(object? sender, RoutedEventArgs? e) => Apply(TextElement.ForegroundProperty, new SolidColorBrush(RichNote.Black));

    /// <summary>For the self-test: select a part of the note (offsets count the letters only, not the line breaks).</summary>
    internal void SelectNote(int start, int length)
    {
        TextPointer? At(int n)
        {
            var p = NoteBox.Document.ContentStart;
            int count = 0;
            while (p != null)
            {
                if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    var run = p.GetTextInRun(LogicalDirection.Forward);
                    if (count + run.Length >= n) return p.GetPositionAtOffset(n - count);
                    count += run.Length;
                }
                p = p.GetNextContextPosition(LogicalDirection.Forward);
            }
            return NoteBox.Document.ContentEnd;
        }
        NoteBox.Selection.Select(At(start)!, At(start + length)!);
    }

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
