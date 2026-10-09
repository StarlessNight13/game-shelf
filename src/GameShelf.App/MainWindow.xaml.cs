using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Interop;
using GameShelf.App.Hosting;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App;

public partial class MainWindow : Window
{
    private readonly IGameLibrarySource _librarySource = new DemoGameLibrarySource();
    private IReadOnlyList<GameEntry> _games = [];
    private IDesktopHost? _host;
    private bool _updatingMonitors;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _host?.Dispose();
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
            _games = await _librarySource.ScanAsync();
            Shelf.SetGames(_games, artworkDirectory);
            if (!IsVisible) return;
            _host = new WindowsDesktopHost(() =>
            {
                var view = new ShelfView();
                view.SetGames(_games, artworkDirectory);
                view.CaseInvoked += Shelf_CaseInvoked;
                return view;
            });
            _host.StateChanged += Host_StateChanged;
            Host_StateChanged(this, EventArgs.Empty);
            var options = Application.Current as App;
            if (options is { MonitorIndex: > 0 })
            {
                if (options.MonitorIndex >= _host.Monitors.Count)
                {
                    HostStatus.Text = "Preview fallback: the requested monitor does not exist.";
                    ModeButton.IsEnabled = true;
                    return;
                }
                MonitorPicker.SelectedIndex = options.MonitorIndex;
            }
            if (options?.StartOnDesktop == true) await ChangeModeAsync(DesktopHostMode.Desktop);
            ModeButton.IsEnabled = true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Could not load preview data",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Host_StateChanged(object? sender, EventArgs e)
    {
        if (_host is null) return;
        var desktop = _host.Mode == DesktopHostMode.Desktop;
        Shelf.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
        DesktopInfo.Visibility = desktop ? Visibility.Visible : Visibility.Collapsed;
        ShelfRow.Height = new GridLength(desktop ? 58 : 478);
        Height = desktop ? 124 : 544;
        Title = desktop ? "Game Shelf - Desktop controls" : "Game Shelf - Preview";
        ModeButton.Content = desktop ? "Use preview" : "Use desktop";
        HostStatus.Text = _host.Status;
        HostStatus.ToolTip = _host.Status;
        _updatingMonitors = true;
        var selected = (MonitorPicker.SelectedItem as DesktopMonitor)?.DeviceName;
        MonitorPicker.ItemsSource = _host.Monitors;
        MonitorPicker.SelectedItem = _host.Monitors.FirstOrDefault(m => m.DeviceName == selected) ?? _host.Monitors.FirstOrDefault();
        _updatingMonitors = false;
        // Keep the independent controller reachable, including after monitor removal.
        var handle = new WindowInteropHelper(this).Handle;
        DesktopNative.GetWindowRect(handle, out var currentRect);
        var monitor = _host.Monitors.FirstOrDefault(m => m.WorkArea.Contains(new Point(currentRect.Left, currentRect.Top)))
            ?? _host.Monitors.FirstOrDefault();
        if (monitor is not null)
        {
            var scale = DesktopNative.GetDpiForWindow(handle) / 96.0;
            var width = (int)Math.Min(1040 * scale, monitor.WorkArea.Width);
            var height = (int)Math.Round(Height * scale);
            var x = (int)(monitor.WorkArea.Left + (monitor.WorkArea.Width - width) / 2);
            var y = desktop ? (int)(monitor.WorkArea.Top + 24 * scale) : (int)Math.Max(monitor.WorkArea.Top, monitor.WorkArea.Bottom - height - 12 * scale);
            DesktopNative.SetWindowPos(handle, 0, x, y, width, height, 0x0014); // NOACTIVATE | NOZORDER
        }
    }

    private async Task ChangeModeAsync(DesktopHostMode mode)
    {
        if (_host is null) return;
        ModeButton.IsEnabled = false;
        MonitorPicker.IsEnabled = false;
        try { await _host.SetModeAsync(mode, (MonitorPicker.SelectedItem as DesktopMonitor)?.DeviceName); }
        finally
        {
            ModeButton.IsEnabled = true;
            MonitorPicker.IsEnabled = true;
        }
    }

    private async void Mode_Click(object sender, RoutedEventArgs e)
        => await ChangeModeAsync(_host?.Mode == DesktopHostMode.Desktop ? DesktopHostMode.Preview : DesktopHostMode.Desktop);

    private async void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingMonitors && _host?.Mode == DesktopHostMode.Desktop) await ChangeModeAsync(DesktopHostMode.Desktop);
    }

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed
            && (ReferenceEquals(e.OriginalSource, WindowLabel) || ReferenceEquals(e.OriginalSource, sender)))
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
