using System.Windows;
using System.Windows.Controls;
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
        try
        {
            GamesList.ItemsSource = await _librarySource.ScanAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Could not load preview data",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void Game_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GameEntry game })
        {
            MessageBox.Show(this,
                $"{game.Title} is a visual demo only. Game launching is planned for Phase 5.",
                "Preview mode", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
