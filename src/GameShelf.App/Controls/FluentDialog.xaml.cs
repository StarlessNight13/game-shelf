using System.Windows;

namespace GameShelf.App.Controls;

public partial class FluentDialog : Window
{
    public FluentDialog(string title, string message, string confirm = "OK", bool cancellable = false)
    {
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        Title = Heading.Text = title;
        Message.Text = message;
        Confirm.Content = confirm;
        Cancel.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
    }

    public static bool Show(Window? owner, string message, string title, string confirm = "OK", bool cancellable = false)
    {
        var dialog = new FluentDialog(title, message, confirm, cancellable);
        if (owner is not null) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
