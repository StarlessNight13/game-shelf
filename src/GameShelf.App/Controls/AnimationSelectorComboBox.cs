using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameShelf.App.Controls;

/// <summary>
/// ComboBox tailored for animation selectors:
/// - Disables mouse-wheel selection changes (scrolls the popup list when open, or forwards
///   scrolling to the parent scroll host when closed).
/// - Commits clicks on enabled option rows immediately and reliably on mouse-down, ignoring
///   scrollbar clicks, and raises <see cref="OptionCommitted"/> even for re-selecting the
///   already-selected option so live previews play right away.
/// - Scrolls the selected item into view when opened so the highlight is always visible.
/// </summary>
public class AnimationSelectorComboBox : ComboBox
{
    public event EventHandler? OptionCommitted;

    /// <summary>
    /// True when the most recent click commit changed <see cref="Selector.SelectedItem"/>
    /// (so <see cref="Selector.SelectionChanged"/> already fired for that click).
    /// </summary>
    public bool LastCommitChangedSelection { get; private set; }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        HandleWheel(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        HandleWheel(e);
    }

    private void HandleWheel(MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;

        if (IsDropDownOpen)
        {
            if (FindPopupScrollViewer() is { } popupScroller)
            {
                var nextOffset = Math.Clamp(
                    popupScroller.VerticalOffset - e.Delta / 3.0,
                    0,
                    popupScroller.ScrollableHeight);
                popupScroller.ScrollToVerticalOffset(nextOffset);
            }
            return;
        }

        // Closed selector: forward scroll to the enclosing page ScrollViewer without changing selection.
        if (VisualTreeHelper.GetParent(this) is UIElement parent)
        {
            var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = this
            };
            parent.RaiseEvent(forwarded);
        }
    }

    protected override void OnDropDownOpened(EventArgs e)
    {
        base.OnDropDownOpened(e);
        if (SelectedItem is null) return;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!IsDropDownOpen || SelectedItem is null) return;
            if (ItemContainerGenerator.ContainerFromItem(SelectedItem) is FrameworkElement container)
                container.BringIntoView();
        }));
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        if (element is ComboBoxItem container)
        {
            container.PreviewMouseLeftButtonDown -= Item_PreviewMouseLeftButtonDown;
            container.PreviewMouseLeftButtonDown += Item_PreviewMouseLeftButtonDown;
        }
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is ComboBoxItem container)
            container.PreviewMouseLeftButtonDown -= Item_PreviewMouseLeftButtonDown;
        base.ClearContainerForItemOverride(element, item);
    }

    private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsDropDownOpen || sender is not ComboBoxItem container || !container.IsEnabled)
            return;
        if (e.OriginalSource is DependencyObject source && FindAncestor<ScrollBar>(source) is not null)
            return;

        var dataItem = ItemContainerGenerator.ItemFromContainer(container);
        var target = dataItem == DependencyProperty.UnsetValue ? container : dataItem;
        LastCommitChangedSelection = !Equals(SelectedItem, target);
        SelectedItem = target;
        IsDropDownOpen = false;
        e.Handled = true;
        OptionCommitted?.Invoke(this, EventArgs.Empty);
    }

    private ScrollViewer? FindPopupScrollViewer()
    {
        if (GetTemplateChild("PART_Popup") is Popup { Child: DependencyObject child })
            return FindDescendant<ScrollViewer>(child);
        return null;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
