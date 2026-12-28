using System.Windows;
using NexOrderDesk.Core;
namespace NexOrderDesk.Views;

/// <summary>Small dialogs: ask for a text (decline reason) or show a new access code once.</summary>
public partial class PromptWindow : Window
{
    private PromptWindow(Window? owner, string title, string message)
    {
        InitializeComponent();
        NexOrderDesk.Core.WindowFrame.Attach(this);
        if (owner != null && owner.IsVisible) Owner = owner; else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = AppInfo.ProductName;
        TitleText.Text = title;
        MessageText.Text = message;
    }

    /// <summary>Returns the typed text, or null when cancelled / left empty.</summary>
    public static string? Ask(Window? owner, string title, string message, string initial = "", bool multiline = false, string okText = "OK")
    {
        var w = new PromptWindow(owner, title, message);
        w.InputBox.Visibility = Visibility.Visible;
        w.InputBox.Text = initial;
        if (multiline)
        {
            w.InputBox.AcceptsReturn = true;
            w.InputBox.TextWrapping = TextWrapping.Wrap;
            w.InputBox.MinHeight = 96;
            w.InputBox.VerticalContentAlignment = VerticalAlignment.Top;
        }
        w.OkButton.Content = okText;
        w.OkButton.IsDefault = !multiline;
        w.Loaded += (_, _) => { w.InputBox.Focus(); w.InputBox.SelectAll(); };
        return w.ShowDialog() == true && w.InputBox.Text.Trim().Length > 0 ? w.InputBox.Text.Trim() : null;
    }

    /// <summary>Shows a newly created access code with a Copy button.</summary>
    /// <summary>A new access code, shown once (1.0.3 with the login name to give with it).</summary>
    public static void ShowCode(Window? owner, string userName, string code, string loginName = "") =>
        ShowSecret(owner, "Access code for " + userName,
                   loginName.Length > 0 ? $"Login name:  {loginName}\nThe user signs in with the login name and this code:" : "The user signs in with this code:",
                   code, "code");

    /// <summary>1.0.3 a secret shown once (an access code, a recovery key) with Copy; closing asks when it was not saved.</summary>
    public static void ShowSecret(Window? owner, string title, string message, string secret, string what)
    {
        var w = new PromptWindow(owner, title, message);
        w.CodePanel.Visibility = Visibility.Visible;
        w.CodeNote.Visibility = Visibility.Visible;
        w.CopyButton.Visibility = Visibility.Visible;
        w.CancelButton.Visibility = Visibility.Collapsed;
        w.CodeText.Text = secret;
        w.OkButton.Content = "I have saved it";
        w.OkButton.IsDefault = false;                 // Enter must not close it by accident
        w.Closing += (_, e) =>
        {
            if (w.DialogResult == true) return;
            if (MessageBox.Show(w, $"Close without saving the {what}? It cannot be shown again.", title,
                                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) e.Cancel = true;
        };
        w.ShowDialog();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(CodeText.Text); CopyButton.Content = "Copied ✔"; } catch { /* clipboard busy */ }
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
