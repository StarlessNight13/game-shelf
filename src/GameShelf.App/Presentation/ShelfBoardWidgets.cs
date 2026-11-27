using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation;

/// <summary>Responsive, accessible widget row for the physical shelf board.</summary>
public sealed class ShelfBoardWidgets : UserControl
{
    private readonly WidgetRow _row;
    private readonly TextBlock _label = new();
    private readonly Button _overflow = new()
    {
        Width = 26,
        Cursor = Cursors.Hand,
        ToolTip = "More shelf controls",
        Content = new Path
        {
            Data = Geometry.Parse("M1,0 A1,1 0 1 1 1,2 A1,1 0 1 1 1,0 M5,0 A1,1 0 1 1 5,2 A1,1 0 1 1 5,0 M9,0 A1,1 0 1 1 9,2 A1,1 0 1 1 9,0")
        }
    };
    private ShelfBoardAppearance _board = ShelfBoardAppearance.Default;
    private TextBlock? _countLabel;
    private Button? _countButton;
    private int _total;
    private int? _matching;
    private bool _isFiltered;

    public ShelfBoardWidgets()
    {
        AutomationProperties.SetName(_overflow, "More shelf controls");
        _overflow.Click += (_, _) => OverflowRequested?.Invoke(this, EventArgs.Empty);
        _row = new WidgetRow { More = _overflow, LegacyLabel = _label, ClipToBounds = true };
        Content = _row;
        ApplyAppearance(_board);
    }

    public event EventHandler<BoardWidgetCommandEventArgs>? WidgetCommand;
    internal event EventHandler? OverflowRequested;
    internal bool HasOverflow => _row.Overflow.Count > 0;
    internal Button OverflowButton => _overflow;

    internal void ApplyAppearance(ShelfBoardAppearance board)
    {
        _board = board;
        var style = board.Style;
        FontFamily = ResolveFontFamily(style.FontFamily);
        FontSize = style.FontSize;
        FontWeight = ResolveFontWeight(style.FontWeight);
        Foreground = board.Foreground;
        ((Path)_overflow.Content).Fill = board.Foreground;
        // BoardText remains the canonical legacy setting. BoardAppearance.Text is only the
        // style library's legacy payload and must not silently override saved board text.
        _label.Text = board.Text;
        _label.TextTrimming = TextTrimming.CharacterEllipsis;
        _label.IsHitTestVisible = false;

        _row.Children.Clear();
        _row.Items.Clear();
        _countLabel = null;
        _countButton = null;
        var widgets = board.Widgets?.Widgets ?? [];
        foreach (var widget in widgets.Where(widget => widget is { Enabled: true } && Enum.IsDefined(widget.Kind) && Enum.IsDefined(widget.Zone))
                     .OrderBy(widget => widget.Order))
        {
            var label = Label(widget.Kind);
            if (widget.Kind == BoardWidgetKind.LibraryLabel && string.IsNullOrWhiteSpace(label)) continue;

            var text = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
            FrameworkElement element = text;
            if (widget.Kind != BoardWidgetKind.LibraryLabel)
            {
                var button = new Button
                {
                    Content = text,
                    FontFamily = FontFamily,
                    FontSize = FontSize,
                    FontWeight = FontWeight,
                    Foreground = Foreground,
                    Padding = new Thickness(4 + style.Spacing / 2, 2, 4 + style.Spacing / 2, 2),
                    Cursor = Cursors.Hand
                };
                AutomationProperties.SetName(button, label);
                button.Click += (_, _) => Invoke(widget.Kind);
                if (widget.Kind == BoardWidgetKind.GameCount)
                {
                    _countLabel = text;
                    _countButton = button;
                }
                element = button;
            }
            else
            {
                text.IsHitTestVisible = false;
                text.Margin = new Thickness(style.TextSpacing + style.Spacing / 2, 0,
                    style.TextSpacing + style.Spacing / 2, 0);
            }
            _row.Items.Add(new(widget, element));
            _row.Children.Add(element);
        }

        // Legacy settings migrate to an enabled label widget; disabled widgets stay hidden.
        _label.Visibility = Visibility.Collapsed;
        _row.Children.Add(_label);
        _row.Children.Add(_overflow);
    }

    internal void UpdateGameCounts(int total, int? matching)
    {
        if (_total == total && _matching == matching && _isFiltered == (matching is not null)) return;
        _total = total;
        _matching = matching;
        _isFiltered = matching is not null;
        if (_countLabel is not null && _countButton is not null)
        {
            _countLabel.Text = Label(BoardWidgetKind.GameCount);
            AutomationProperties.SetName(_countButton, _countLabel.Text);
        }
    }

    internal StackPanel CreateOverflowContent()
    {
        var content = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        foreach (var kind in _row.Overflow)
        {
            var label = Label(kind);
            if (kind == BoardWidgetKind.LibraryLabel)
            {
                content.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
                continue;
            }
            var button = new Button
            {
                Content = label,
                MinHeight = 32,
                Padding = new Thickness(10, 3, 10, 3),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Cursor = Cursors.Hand
            };
            button.Click += (_, _) => Invoke(kind);
            content.Children.Add(button);
        }
        return content;
    }

    internal static FontFamily ResolveFontFamily(string? name) =>
        new(string.IsNullOrWhiteSpace(name) ? "Segoe UI" : name);

    internal static FontWeight ResolveFontWeight(BoardFontWeight weight) => weight switch
    {
        BoardFontWeight.Bold => FontWeights.Bold,
        BoardFontWeight.SemiBold => FontWeights.SemiBold,
        BoardFontWeight.Medium => FontWeights.Medium,
        _ => FontWeights.Normal
    };

    private void Invoke(BoardWidgetKind kind) => WidgetCommand?.Invoke(this, new(kind));

    private string Label(BoardWidgetKind kind) => kind switch
    {
        BoardWidgetKind.GameCount => _matching is int matching
            ? $"{matching} of {_total} games" : $"{_total} games",
        BoardWidgetKind.LibraryLabel => _board.Text ?? string.Empty,
        BoardWidgetKind.Search => "Search",
        BoardWidgetKind.Favorites => "Favorites",
        BoardWidgetKind.SourceFilter => "Sources",
        BoardWidgetKind.Settings => "Settings",
        _ => "Menu"
    };

    private sealed record WidgetItem(BoardWidget Widget, FrameworkElement Element);

    private sealed class WidgetRow : Panel
    {
        private const double TitleGap = 8;
        private static readonly BoardWidgetZone[] ZonePriority =
            [BoardWidgetZone.Center, BoardWidgetZone.Left, BoardWidgetZone.Right];

        internal List<WidgetItem> Items { get; } = [];
        internal Button More { get; init; } = null!;
        internal TextBlock LegacyLabel { get; init; } = null!;
        internal IReadOnlyList<BoardWidgetKind> Overflow { get; private set; } = [];

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement child in InternalChildren)
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            var center = Items.Where(item => item.Widget.Zone == BoardWidgetZone.Center).Sum(ItemWidth);
            var left = Items.Where(item => item.Widget.Zone == BoardWidgetZone.Left).Sum(ItemWidth);
            var right = Items.Where(item => item.Widget.Zone == BoardWidgetZone.Right).Sum(ItemWidth);
            var title = LegacyLabel.DesiredSize.Width;
            var height = InternalChildren.Cast<UIElement>().Select(child => child.DesiredSize.Height).DefaultIfEmpty().Max();
            return new Size(Math.Min(available.Width, center + title + (center > 0 && title > 0 ? TitleGap : 0) + 2 * Math.Max(left, right)),
                Math.Min(available.Height, height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var visible = Pack(finalSize, 0);
            var moreWidth = 0d;
            if (visible.Count != Items.Count)
            {
                moreWidth = Math.Min(More.DesiredSize.Width, finalSize.Width);
                visible = Pack(finalSize, moreWidth);
            }
            Overflow = Items.Where(item => !visible.Contains(item)).Select(item => item.Widget.Kind).ToArray();

            var zones = ZonePriority.ToDictionary(zone => zone,
                zone => Items.Where(item => item.Widget.Zone == zone && visible.Contains(item)).ToArray());
            var left = zones[BoardWidgetZone.Left].Sum(ItemWidth);
            var right = zones[BoardWidgetZone.Right].Sum(ItemWidth) + moreWidth;
            var center = zones[BoardWidgetZone.Center].Sum(ItemWidth);
            var centerStart = (finalSize.Width - center) / 2;
            var titleRoom = center > 0 ? centerStart - left - TitleGap : finalSize.Width - 2 * Math.Max(left, right);
            var titleWidth = LegacyLabel.DesiredSize.Height <= finalSize.Height
                ? Math.Clamp(titleRoom, 0, LegacyLabel.DesiredSize.Width) : 0;
            var titleStart = center > 0 ? centerStart - TitleGap - titleWidth : (finalSize.Width - titleWidth) / 2;

            Arrange(LegacyLabel, titleStart, titleWidth, finalSize.Height);
            ArrangeZone(zones[BoardWidgetZone.Center], centerStart, finalSize.Height);
            ArrangeZone(zones[BoardWidgetZone.Left], 0, finalSize.Height);
            ArrangeZone(zones[BoardWidgetZone.Right], finalSize.Width - right, finalSize.Height);
            Arrange(More, finalSize.Width - moreWidth, moreWidth, finalSize.Height, stretchHeight: true);
            foreach (var item in Items)
                if (!visible.Contains(item)) Arrange(item.Element, 0, 0, 0);

            return finalSize;
        }

        private HashSet<WidgetItem> Pack(Size size, double moreWidth)
        {
            var visible = new HashSet<WidgetItem>();
            var widths = new double[3];
            widths[(int)BoardWidgetZone.Right] = moreWidth;
            foreach (var zone in ZonePriority)
            {
                foreach (var item in Items.Where(item => item.Widget.Zone == zone))
                {
                    // The overflow affordance remains usable on the minimum 8-DIP board;
                    // only omit a tall item rather than preventing later short controls.
                    if (item.Element.DesiredSize.Height > size.Height) continue;
                    widths[(int)zone] += ItemWidth(item);
                    var left = widths[(int)BoardWidgetZone.Left];
                    var center = widths[(int)BoardWidgetZone.Center];
                    var right = widths[(int)BoardWidgetZone.Right];
                    var needed = center > 0 ? center + 2 * Math.Max(left, right) : left + right;
                    if (needed > size.Width)
                    {
                        widths[(int)zone] -= ItemWidth(item);
                        break;
                    }
                    visible.Add(item);
                }
            }
            return visible;
        }

        private static double ItemWidth(WidgetItem item) => item.Element.DesiredSize.Width;

        private static void ArrangeZone(IEnumerable<WidgetItem> items, double x, double height)
        {
            foreach (var item in items)
            {
                Arrange(item.Element, x, ItemWidth(item), height);
                x += ItemWidth(item);
            }
        }

        private static void Arrange(FrameworkElement element, double x, double width, double availableHeight, bool stretchHeight = false)
        {
            if (element.Visibility == Visibility.Collapsed) return;
            var height = stretchHeight ? availableHeight : Math.Min(availableHeight, element.DesiredSize.Height);
            element.Visibility = width > 0 && height > 0 ? Visibility.Visible : Visibility.Hidden;
            element.Arrange(new Rect(x, (availableHeight - height) / 2, width, height));
        }
    }
}

public sealed class BoardWidgetCommandEventArgs(BoardWidgetKind kind) : EventArgs
{
    public BoardWidgetKind Kind { get; } = kind;
}
