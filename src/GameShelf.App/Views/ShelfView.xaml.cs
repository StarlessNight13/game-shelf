using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.Core.Catalog;
using GameShelf.App.Artwork;

namespace GameShelf.App.Views;

public partial class ShelfView : UserControl
{
    public static readonly DependencyProperty MenuProperty = DependencyProperty.Register(
        nameof(Menu), typeof(ShelfMenu), typeof(ShelfView));
    private GameCase? _activeCase;
    private GameCase? _focusedCase;
    private Point? _lastPointer;

    public ShelfView() => InitializeComponent();

    public event EventHandler<GameEntry>? CaseInvoked;
    public ShelfMenu? Menu { get => (ShelfMenu?)GetValue(MenuProperty); set => SetValue(MenuProperty, value); }

    /// <summary>Visible face/scrollbar bounds in this view's DIPs, without transparent padding.</summary>
    public IReadOnlyList<Rect> GetInteractiveBounds()
    {
        var bounds = new List<Rect>();
        var presenter = FindDescendant<ScrollContentPresenter>(Viewport);
        if (presenter is null || !IsLoaded) return bounds;
        var viewport = presenter.TransformToAncestor(this).TransformBounds(new Rect(presenter.RenderSize));
        if (Menu is { IsVisible: true } menu)
        {
            var menuBounds = menu.TransformToAncestor(this).TransformBounds(new Rect(menu.RenderSize));
            menuBounds.Intersect(viewport);
            if (!menuBounds.IsEmpty && menuBounds.Width > 0 && menuBounds.Height > 0) bounds.Add(menuBounds);
        }
        foreach (var item in Cases.Items)
        {
            var gameCase = FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item));
            if (gameCase is null) continue;
            var rect = gameCase.TransformToAncestor(this).TransformBounds(new Rect(gameCase.RenderSize));
            rect.Intersect(viewport);
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0) bounds.Add(rect);
        }
        var scrollbar = FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(Viewport, bar => bar.IsVisible);
        if (scrollbar is { IsVisible: true, ActualHeight: > 0, ActualWidth: > 0 })
            bounds.Add(scrollbar.TransformToAncestor(this).TransformBounds(new Rect(scrollbar.RenderSize)));
        return bounds;
    }

    private static T? FindDescendant<T>(DependencyObject element, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T match && (predicate is null || predicate(match))) return match;
            if (FindDescendant(child, predicate) is T descendant) return descendant;
        }
        return null;
    }

    public void SetGames(IReadOnlyList<GameEntry> games, string? artworkDirectory = null,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork = null)
    {
        Activate(null);
        _focusedCase = null;
        Cases.ItemsSource = games.Select(game => new GameCasePresentation(game, artworkDirectory,
            cachedArtwork?.GetValueOrDefault(game.Id))).ToArray();
    }

    private void Shelf_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var pointer = e.GetPosition(this);
        // Layout can generate MouseMove/enter events under a stationary pointer.
        // Only physical motion may transfer ownership to a neighboring case.
        if (_lastPointer is Point previous && (pointer - previous).Length < 0.5) return;
        _lastPointer = pointer;
        if (Menu is { } menu && menu.TransformToAncestor(this).TransformBounds(new Rect(menu.RenderSize)).Contains(pointer))
        {
            Activate(null);
            menu.SetHovered(true);
            return;
        }
        Menu?.SetHovered(false);
        var gameCase = FindCase(InputHitTest(pointer) as DependencyObject);
        if (gameCase is not null) Activate(gameCase);
        // A 2-DIP seam keeps the current case open; empty space clears it.
        else if (FindCaseNearSeam(pointer) is null) Activate(_focusedCase);
    }

    private GameCase? FindCaseNearSeam(Point pointer)
    {
        foreach (var item in Cases.Items)
        {
            var container = Cases.ItemContainerGenerator.ContainerFromItem(item) as DependencyObject;
            var gameCase = FindDescendantCase(container);
            if (gameCase is null) continue;
            var bounds = gameCase.TransformToAncestor(this).TransformBounds(new Rect(gameCase.RenderSize));
            bounds.Inflate(2, 0);
            if (bounds.Contains(pointer)) return gameCase;
        }
        return null;
    }

    private void Shelf_MouseLeave(object sender, MouseEventArgs e)
    {
        _lastPointer = null;
        Menu?.SetHovered(false);
        Activate(_focusedCase);
    }

    private void Shelf_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _focusedCase = FindCase(e.NewFocus as DependencyObject);
        if (_focusedCase is not null) Activate(_focusedCase);
        else if (Menu?.IsKeyboardFocusWithin == true) Activate(null);
    }

    private void Shelf_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (FindCase(e.NewFocus as DependencyObject) is not null) return;
        _focusedCase = null;
        if (!IsMouseOver) Activate(null);
    }

    private void Activate(GameCase? gameCase)
    {
        if (ReferenceEquals(_activeCase, gameCase)) return;
        _activeCase?.SetExpanded(false);
        _activeCase = gameCase;
        _activeCase?.SetExpanded(true);
    }

    private void Case_Click(object sender, RoutedEventArgs e)
    {
        if (sender is GameCase { DataContext: GameCasePresentation item })
        {
            CaseInvoked?.Invoke(this, item.Game);
        }
    }

    private static GameCase? FindCase(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is GameCase gameCase) return gameCase;
            element = VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    private static GameCase? FindDescendantCase(DependencyObject? element)
    {
        if (element is GameCase gameCase) return gameCase;
        if (element is null) return null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var result = FindDescendantCase(VisualTreeHelper.GetChild(element, i));
            if (result is not null) return result;
        }
        return null;
    }
}
