using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

public enum BoardShelfPreviewState { Idle, Expanded, Menu }

/// <summary>An isolated, noninteractive shelf using placeholder artwork and demo games.</summary>
public sealed class BoardShelfPreview : UserControl
{
    private static readonly GameEntry[] Games = Enumerable.Range(1, 8)
        .Select(i => new GameEntry($"preview-{i}", $"Demo game {i}", "DEMO",
            new[] { "#774C55", "#52677C", "#766B4F", "#536B5D" }[(i - 1) % 4], IsDemo: true))
        .ToArray();
    private readonly ShelfMenu _board = new();
    private readonly ShelfView _shelf = new();
    private readonly Border _menu;
    private readonly Viewbox _viewbox;
    private BoardShelfPreviewState _state;
    private DispatcherOperation? _pendingState;

    public BoardShelfPreview()
    {
        _shelf.Menu = _board;
        _shelf.SetGames(Games);
        _shelf.SetUnfilteredVisibleCount(Games.Length);
        _board.UpdateGameCounts(Games.Length, Games.Length, false);
        _shelf.SetSuspended(true);
        _shelf.Focusable = false;
        _menu = CreateMenu();
        var content = new StackPanel { Orientation = Orientation.Vertical };
        content.Children.Add(_menu);
        content.Children.Add(_shelf);
        _viewbox = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = content };
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = "Preview · demo games and placeholder artwork", Margin = new Thickness(0, 0, 0, 6) });
        root.Children.Add(_viewbox);
        Content = root;
        Loaded += (_, _) => ApplyState();
        Unloaded += (_, _) => { _pendingState?.Abort(); _pendingState = null; };
        UpdatePreview(new UserSettings());
    }

    public BoardShelfPreviewState State
    {
        get => _state;
        set { _state = value; ApplyState(); }
    }

    public void UpdatePreview(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _board.Appearance = ShelfBoardAppearance.From(settings, out _);
        _shelf.ItemScale = settings.ShelfItemScale;
        _shelf.Width = _shelf.PreferredWidth;
        var appearance = _board.Appearance;
        var palette = appearance.MenuPalette;
        _menu.Background = palette.Background;
        _menu.BorderBrush = palette.Border;
        if (_menu.Child is StackPanel content)
        {
            foreach (var child in content.Children.OfType<Control>())
            {
                child.Foreground = palette.Foreground;
                child.Margin = new Thickness(0, 0, 0, appearance.Style.MenuSpacing);
            }
            foreach (var text in content.Children.OfType<TextBlock>()) text.Foreground = palette.Foreground;
        }
        _menu.LayoutTransform = new ScaleTransform(settings.DropdownFontSize / UserSettings.DefaultDropdownFontSize, settings.DropdownFontSize / UserSettings.DefaultDropdownFontSize);
        ApplyState();
    }

    private void ApplyState()
    {
        _menu.Visibility = _state == BoardShelfPreviewState.Menu ? Visibility.Visible : Visibility.Collapsed;
        _pendingState?.Abort();
        if (!IsLoaded) return;
        _pendingState = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _pendingState = null;
            if (!IsLoaded) return;
            var cases = Descendants<GameCase>(_shelf).ToArray();
            for (var i = 0; i < cases.Length; i++) cases[i].Expansion = _state == BoardShelfPreviewState.Expanded && i == 3 ? 1 : 0;
        }));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static Border CreateMenu()
    {
        var content = new StackPanel { Margin = new Thickness(18, 12, 18, 12) };
        content.Children.Add(new TextBlock { Text = "GAME SHELF · DEMO", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xB3, 0xBA, 0xC4)), Margin = new Thickness(0, 0, 0, 10) });
        foreach (var label in new[] { "Refresh library", "Add game (.exe)…", "Settings", "Exit Game Shelf" })
            content.Children.Add(new Button { Content = label, Height = 32, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Left, Focusable = false });
        content.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x44, 0x50, 0x5F)), Margin = new Thickness(0, 8, 0, 10) });
        content.Children.Add(new TextBlock { Text = "PREVIEW MODE · NO LAUNCHING", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0x9E, 0xA7, 0xB3)) });
        return new Border { Child = content, Width = 292, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
    }
}
