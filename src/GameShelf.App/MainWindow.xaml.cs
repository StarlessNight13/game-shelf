using System.Windows;
using System.Windows.Input;
using GameShelf.Core.Catalog;

namespace GameShelf.App;

public partial class MainWindow : Window
{
    private readonly IGameLibrarySource _librarySource = new DemoGameLibrarySource();

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, workArea.Width);
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 12);

        try
        {
            var artworkDirectory = (Application.Current as App)?.SampleArtworkDirectory;
            Shelf.SetGames(await _librarySource.ScanAsync(), artworkDirectory);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Could not load preview data",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.Button)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Shelf_CaseInvoked(object? sender, GameEntry game)
    {
        MessageBox.Show(this,
            $"{game.Title} is a visual demo only. Game launching is planned for Phase 5.",
            "Preview mode", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
