using System.Windows;
using System.Windows.Controls;

namespace GameShelf.App.Controls;

/// <summary>Asks for one name and says why it cannot be used.</summary>
public partial class NameDialog : Window
{
    private readonly Func<string, string?> _check;

    /// <param name="check">Returns the problem with a name, or null.</param>
    public NameDialog(string title, string name, Func<string, string?> check)
    {
        _check = check;
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        Title = Heading.Text = title;
        Entry.Text = name;
        Entry.SelectAll();
        Validate();
    }

    public static string? Show(Window? owner, string title, string name, Func<string, string?> check)
    {
        var dialog = new NameDialog(title, name, check);
        if (owner is not null) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true ? dialog.Entry.Text.Trim() : null;
    }

    private void Entry_TextChanged(object sender, TextChangedEventArgs e) => Validate();

    private void Validate()
    {
        if (Confirm is null) return;
        var problem = _check(Entry.Text);
        Confirm.IsEnabled = problem is null;
        Problem.Text = problem ?? "";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
