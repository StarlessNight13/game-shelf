using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;

namespace GameShelf.App.Details;

/// <summary>
/// A small label in spaced capitals, which WPF text cannot space by itself. It wraps between words.
/// <see cref="Text"/> keeps its normal casing, which is also what screen readers get.
/// </summary>
internal sealed class TrackedText : FrameworkElement
{
    internal static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(TrackedText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly List<(FormattedText Letter, Point At)> _letters = [];

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>Extra room after each letter, in DIPs.</summary>
    public double Tracking { get; set; } = 0.9;

    protected override Size MeasureOverride(Size available) => Arrange(available.Width);

    protected override Size ArrangeOverride(Size final)
    {
        Arrange(final.Width);
        return final;
    }

    protected override void OnRender(DrawingContext context)
    {
        foreach (var (letter, at) in _letters) context.DrawText(letter, at);
    }

    private Size Arrange(double limit)
    {
        _letters.Clear();
        var typeface = new Typeface(TextElement.GetFontFamily(this), TextElement.GetFontStyle(this), TextElement.GetFontWeight(this), TextElement.GetFontStretch(this));
        var (size, brush, dpi) = (TextElement.GetFontSize(this), TextElement.GetForeground(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        FormattedText Format(string text) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, dpi);
        var (x, y, width, line) = (0.0, 0.0, 0.0, Format("X").Height * 1.15);
        var space = Format(" ").WidthIncludingTrailingWhitespace + Tracking;
        foreach (var word in Text.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var letters = new List<FormattedText>();
            for (var parts = StringInfo.GetTextElementEnumerator(word); parts.MoveNext();) letters.Add(Format(parts.GetTextElement()));
            var length = letters.Sum(letter => letter.WidthIncludingTrailingWhitespace + Tracking) - Tracking;
            if (x > 0 && x + length > limit + 0.01) (x, y) = (0, y + line);
            foreach (var letter in letters)
            {
                _letters.Add((letter, new Point(x, y)));
                x += letter.WidthIncludingTrailingWhitespace + Tracking;
            }
            width = Math.Max(width, x - Tracking);
            x += space;
        }
        return new Size(Math.Min(width, limit), _letters.Count == 0 ? 0 : y + line);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TrackedText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetNameCore() => AutomationProperties.GetName(Owner) is { Length: > 0 } name ? name : ((TrackedText)Owner).Text;
    }
}
