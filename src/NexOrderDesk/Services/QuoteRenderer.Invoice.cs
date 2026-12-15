using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexOrderDesk.Cloud;
namespace NexOrderDesk.Services;

/// <summary>What an invoice page shows besides the invoice itself (the order it is for, what was paid so far).</summary>
public sealed record InvoiceContext(string OrderNumber, DateTime? DeliveryDate, decimal PaidSoFar, bool ShowPaid);

/// <summary>
/// v0.6.14 invoices on the same Pro / Iro letterheads and page layout as the quotations (no second letterhead system):
/// INVOICE title, bill-to and the invoice details, Description | Qty | Unit Price | Amount, sub total, discount,
/// additional charges, total (and, when chosen, paid so far and the balance due), notes and the account details.
/// </summary>
public static partial class QuoteRenderer
{
    private const double InvQtyW = 64, InvUnitW = 112, InvAmountW = 124;

    public static decimal Subtotal(OrderInvoiceRow inv) => inv.Items.Sum(i => i.Amount);
    public static decimal Total(OrderInvoiceRow inv) => Math.Max(0, Subtotal(inv) - Math.Max(0, inv.Discount) + Math.Max(0, inv.Extra));

    public static List<FrameworkElement> BuildInvoicePages(OrderInvoiceRow inv, InvoiceContext ctx, LetterheadDef lh, ImageSource? letterhead)
    {
        UseTheme(lh, inv.Letterhead);
        var blocks = new List<(FrameworkElement El, bool IsRow)>
        {
            (InvoiceHeader(inv, ctx), false),
            (InvoiceTableHeader(), false),
        };
        for (int i = 0; i < inv.Items.Count; i++) blocks.Add((InvoiceRow(inv.Items[i], i % 2 == 1), true));
        if (inv.Items.Count == 0) blocks.Add((RowBox(Text("No items.", 11, FontWeights.Normal, Brushes.Gray, new Thickness(12, 10, 0, 10)), false), true));
        blocks.Add((InvoiceTotals(inv, ctx), true));
        if (inv.Notes.Trim().Length > 0) blocks.Add((Terms(inv.Notes), false));
        var closing = new Grid { Margin = new Thickness(0, 26, 0, 0) };
        closing.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        closing.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sign = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        sign.Children.Add(new Border { Height = 1, Width = 170, Background = Line, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 36, 0, 4) });
        sign.Children.Add(Text("Authorised signature", 10.5, FontWeights.Normal, Ink, new Thickness(0), TextAlignment.Left, Sans));
        if (inv.CreatedByName.Trim().Length > 0) sign.Children.Add(Text(inv.CreatedByName.Trim(), 10.5, FontWeights.SemiBold, Ink, new Thickness(0, 1, 0, 0), TextAlignment.Left, Sans));
        closing.Children.Add(sign);
        if (lh.Payment.Trim().Length > 0) { var acc = AccountBox(lh); Grid.SetColumn(acc, 1); acc.Margin = new Thickness(16, 0, 0, 0); closing.Children.Add(acc); }
        blocks.Add((closing, false));
        return Layout(blocks, InvoiceTableHeader, "Invoice " + inv.InvoiceNo, lh, letterhead);
    }

    private static FrameworkElement InvoiceHeader(OrderInvoiceRow inv, InvoiceContext ctx)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var title = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        title.Children.Add(Text("INVOICE", 22, FontWeights.Bold, Ink, new Thickness(0), TextAlignment.Center, Sans));
        var rule = new Grid { Height = 4, Margin = new Thickness(0, 4, 0, 0), Width = 150 };
        rule.Children.Add(new Border { Height = 1.2, Background = Navy, VerticalAlignment = VerticalAlignment.Center });
        rule.Children.Add(new Border { Height = 3.2, Width = 60, Background = Navy, CornerRadius = new CornerRadius(1.6), HorizontalAlignment = HorizontalAlignment.Center });
        title.Children.Add(rule);
        sp.Children.Add(title);

        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        var bill = new StackPanel();
        bill.Children.Add(Text("BILL TO", 9, FontWeights.SemiBold, Brushes.Gray, new Thickness(0, 0, 0, 3), TextAlignment.Left, Sans));
        bill.Children.Add(Text(inv.Customer.Trim().Length > 0 ? inv.Customer.Trim() : "-", 13.5, FontWeights.Bold, Ink, new Thickness(0)));
        foreach (var line in inv.CustomerAddress.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            bill.Children.Add(Text(line, 11.5, FontWeights.Normal, Ink, new Thickness(0)));
        if (inv.CustomerPhone.Trim().Length > 0) bill.Children.Add(Text(inv.CustomerPhone.Trim(), 11.5, FontWeights.Normal, Ink, new Thickness(0, 1, 0, 0)));
        g.Children.Add(bill);

        var details = new Grid { Margin = new Thickness(12, 0, 0, 0) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = new List<(string, string)> { ("Invoice No", inv.InvoiceNo), ("Issue date", inv.IssueDate.ToString("dd MMM yyyy")) };
        if (ctx.OrderNumber.Length > 0) rows.Add(("Order No", ctx.OrderNumber));
        if (ctx.DeliveryDate is { } dd) rows.Add(("Delivery", dd.ToString("dd MMM yyyy")));
        for (int i = 0; i < rows.Count; i++)
        {
            details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = Text(rows[i].Item1, 10.5, FontWeights.Normal, Brushes.Gray, new Thickness(0, 1, 0, 1), TextAlignment.Left, Sans);
            var v = Text(rows[i].Item2, 11.5, i == 0 ? FontWeights.Bold : FontWeights.SemiBold, Ink, new Thickness(0, 1, 0, 1), TextAlignment.Right, Sans);
            Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
            details.Children.Add(k); details.Children.Add(v);
        }
        Grid.SetColumn(details, 1);
        g.Children.Add(details);
        sp.Children.Add(g);
        if (inv.Title.Trim().Length > 0) sp.Children.Add(Text(inv.Title.Trim(), 12.5, FontWeights.SemiBold, Ink, new Thickness(0, 14, 0, 0)));
        return sp;
    }

    private static Grid InvoiceColumns()
    {
        var g = new Grid();
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(InvQtyW), new GridLength(InvUnitW), new GridLength(InvAmountW) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    private static FrameworkElement InvoiceTableHeader()
    {
        var g = InvoiceColumns();
        string[] heads = { "Description", "Qty", "Unit Price (Rs)", "Amount (Rs)" };
        for (int i = 0; i < heads.Length; i++)
        {
            var b = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(i > 0 ? 1 : 0, 0, 0, 0), Padding = new Thickness(8, 7, 8, 7),
                                 Child = Text(heads[i], 11.5, FontWeights.SemiBold, Brushes.White, new Thickness(0), i == 0 ? TextAlignment.Left : TextAlignment.Right, Sans) };
            Grid.SetColumn(b, i); g.Children.Add(b);
        }
        return new Border { Background = Navy, CornerRadius = new CornerRadius(5, 5, 0, 0), Margin = new Thickness(0, 4, 0, 0), Child = g };
    }

    private static FrameworkElement InvoiceRow(InvoiceItem it, bool shaded)
    {
        var g = InvoiceColumns();
        void Put(int col, string text, FontWeight w, TextAlignment a)
        {
            var b = new Border { BorderBrush = Line, BorderThickness = new Thickness(col > 0 ? 1 : 0, 0, 0, 0), Padding = new Thickness(8, 6, 8, 6),
                                 Child = Text(text, 11.5, w, Ink, new Thickness(0), a, col == 0 ? null : Sans) };
            Grid.SetColumn(b, col); g.Children.Add(b);
        }
        Put(0, it.Description, FontWeights.SemiBold, TextAlignment.Left);
        Put(1, it.Qty == Math.Round(it.Qty) ? it.Qty.ToString("#,##0") : it.Qty.ToString("#,##0.##"), FontWeights.Normal, TextAlignment.Right);
        Put(2, Money(it.Unit), FontWeights.Normal, TextAlignment.Right);
        Put(3, Money(it.Amount), FontWeights.SemiBold, TextAlignment.Right);
        return new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 1, 1), Background = shaded ? Cell : Brushes.White, Child = g };
    }

    private static FrameworkElement InvoiceTotals(OrderInvoiceRow inv, InvoiceContext ctx)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Width = InvUnitW + InvAmountW + 120, Margin = new Thickness(0, 8, 0, 0) };
        void Line2(string k, string v, bool strong = false, bool big = false)
        {
            var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var val = Text(v, big ? 14 : 11.5, strong ? FontWeights.Bold : FontWeights.Normal, Ink, new Thickness(0), TextAlignment.Right, Sans);
            DockPanel.SetDock(val, Dock.Right);
            d.Children.Add(val);
            d.Children.Add(Text(k, big ? 13 : 11.5, strong ? FontWeights.Bold : FontWeights.Normal, Ink, new Thickness(0), TextAlignment.Left, Sans));
            sp.Children.Add(d);
        }
        Line2("Sub total", "Rs " + Money(Subtotal(inv)));
        if (inv.Discount > 0) Line2("Discount", "- Rs " + Money(inv.Discount));
        if (inv.Extra > 0) Line2("Additional charges", "Rs " + Money(inv.Extra));
        sp.Children.Add(new Border { Height = 1.5, Background = Navy, Margin = new Thickness(0, 4, 0, 4) });
        Line2("Total", "Rs " + Money(inv.Total), true, true);
        if (ctx.ShowPaid && ctx.PaidSoFar > 0)
        {
            Line2("Paid", "Rs " + Money(ctx.PaidSoFar));
            Line2("Balance due", "Rs " + Money(Math.Max(0, inv.Total - ctx.PaidSoFar)), true);
        }
        return sp;
    }
}
