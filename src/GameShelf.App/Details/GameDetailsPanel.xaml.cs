using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.Core.Playtime;

namespace GameShelf.App.Details;

/// <summary>The details floating in the beam, without a card. It only displays and raises requests; it never launches anything.</summary>
public partial class GameDetailsPanel : UserControl
{
    private const double ChartHeight = 46, ShortNotes = 56;
    private readonly bool _highContrast;
    private Brush _accent;
    private bool _allNotes;

    internal GameDetailsPanel(Color light, bool highContrast)
    {
        InitializeComponent();
        _highContrast = highContrast;
        _accent = new SolidColorBrush(SpotlightLight.Muted(light));
        _accent.Freeze();
        if (highContrast)
        {
            Texts.Effect = null;
            _accent = SystemColors.HighlightBrush;
            Foreground = SystemColors.WindowTextBrush;
            Face.Background = SystemColors.WindowBrush;
            Face.BorderBrush = SystemColors.WindowTextBrush;
            Face.BorderThickness = new Thickness(2);
            Frame.Visibility = Visibility.Collapsed;
            MessageFrame.BorderBrush = SystemColors.WindowTextBrush;
            CloseButton.Background = SystemColors.WindowBrush;
            NotesToggle.FocusVisualStyle = CloseButton.FocusVisualStyle = (Style)FindResource(SystemParameters.FocusVisualStyleKey);
        }
    }

    internal event EventHandler? CloseRequested;
    /// <summary>The content wants another height.</summary>
    internal event EventHandler? SizeRequested;

    internal void Show(GameDetails details)
    {
        AutomationProperties.SetName(this, "Details for " + details.Title);
        GameTitle.Text = details.Title;
        AutomationProperties.SetName(Logo, details.Title);
        Summary.Text = details.Summary;
        SetText(Message, details.Message);
        MessageFrame.Visibility = Message.Visibility;
        // Only waiting for the first session: quiet, in the place of the chart. Anything the user can act on stays clear.
        var waiting = details.IsWaiting;
        MessageFrame.BorderThickness = new Thickness(waiting ? 1 : 0);
        MessageFrame.Padding = waiting ? new Thickness(12, 8, 12, 8) : default;
        MessageFrame.MinHeight = waiting ? ChartHeight + 10 : 0;
        Message.FontSize = waiting ? 12 : FontSize;
        Message.Opacity = _highContrast ? 1 : waiting ? 0.5 : 0.9;
        SetText(Notes, details.Notes);
        Figures.Visibility = details.Stats is null ? Visibility.Collapsed : Visibility.Visible;
        if (details.Stats is not { } stats) return;
        Total.Text = PlaytimeText.Duration(stats.TotalSeconds);
        LastPlayed.Text = details.LastPlayed;
        TotalCaption.Text = stats.TotalFromSteam ? "Total on Steam" : "Total";
        // Steam keeps no sessions, so a game known only from there has nothing to put in the other figures.
        var recorded = stats.Sessions > 0;
        RecordedFigures.Visibility = recorded ? Visibility.Visible : Visibility.Collapsed;
        SessionsCaption.Text = recorded ? "Sessions" : "Last 2 weeks";
        Sessions.Text = recorded ? stats.Sessions.ToString() : stats.SteamTwoWeeksSeconds > 0 ? PlaytimeText.Duration(stats.SteamTwoWeeksSeconds) : "–";
        if (!recorded) return;
        Average.Text = PlaytimeText.Duration(stats.AverageSeconds);
        Longest.Text = stats.LongestSeconds > 0 ? PlaytimeText.Duration(stats.LongestSeconds) : "–";
        Week.Text = stats.WeekSeconds > 0 ? PlaytimeText.Duration(stats.WeekSeconds) : "–";
        ShowChart(stats.DailySeconds);
    }

    /// <summary>The size the current content wants. Pending changes are laid out first, or an old height would be kept.</summary>
    internal Size MeasureContent()
    {
        Height = double.NaN;
        // At full length first: only notes that do not fit get the button.
        Notes.MaxHeight = double.PositiveInfinity;
        UpdateLayout();
        Measure(new Size(Width, double.PositiveInfinity));
        var isLong = Notes.DesiredSize.Height > ShortNotes;
        NotesToggle.Visibility = isLong ? Visibility.Visible : Visibility.Collapsed;
        NotesToggle.Content = _allNotes ? "Show less" : "Show more";
        AutomationProperties.SetName(NotesToggle, _allNotes ? "Show less of the notes" : "Show all notes");
        if (isLong && !_allNotes) Notes.MaxHeight = ShortNotes;
        UpdateLayout();
        Measure(new Size(Width, double.PositiveInfinity));
        return DesiredSize;
    }

    /// <summary>The game's picture on the right, which widens the panel. High Contrast leaves it out.</summary>
    internal void ShowArtwork(BitmapSource? artwork)
    {
        var shown = artwork is not null && !_highContrast;
        ArtworkFace.Background = shown ? new ImageBrush(artwork) { Stretch = Stretch.UniformToFill } : null;
        Artwork.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        Width = shown ? 610 : 380;
    }

    internal bool HasLogo => Logo.Source is not null;

    internal void ShowLogo(BitmapSource? logo)
    {
        Logo.Source = logo is null ? null : WithoutPadding(logo);
        Logo.Visibility = logo is null ? Visibility.Collapsed : Visibility.Visible;
        GameTitle.Visibility = logo is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Many logos come with clear borders of their own, which would put them out of line with everything else.</summary>
    internal static BitmapSource WithoutPadding(BitmapSource logo)
    {
        var (width, height) = (logo.PixelWidth, logo.PixelHeight);
        var pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(logo, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
        var (left, top, right, bottom) = (width, height, -1, -1);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (pixels[(y * width + x) * 4 + 3] < 40) continue;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), y);
            }
        if (right < 0 || right - left + 1 == width && bottom - top + 1 == height) return logo;
        var cropped = new CroppedBitmap(logo, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        cropped.Freeze();
        return cropped;
    }

    private void ShowChart(IReadOnlyList<double> days)
    {
        var most = days.Max();
        Chart.Children.Clear();
        foreach (var seconds in days)
            Chart.Children.Add(new Border
            {
                Background = _accent, CornerRadius = new CornerRadius(2, 2, 0, 0), Margin = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Bottom, Opacity = seconds > 0 ? 0.9 : 0.35,
                // A day with any play stays visible next to a much longer one.
                Height = seconds > 0 ? Math.Max(4, ChartHeight * seconds / most) : 2
            });
        ChartCaption.Text = most > 0 ? $"Last {days.Count} days · longest day {PlaytimeText.Duration(most)}" : $"No sessions recorded in the last {days.Count} days";
        AutomationProperties.SetName(Chart, ChartCaption.Text);
    }

    private static void SetText(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void NotesToggle_Click(object sender, RoutedEventArgs e)
    {
        _allNotes = !_allNotes;
        SizeRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The focus is usually outside the scrolling part, which then never sees these keys itself.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Scroll(e.Key);
    }

    /// <summary>False when everything fits or the key does not scroll.</summary>
    internal bool Scroll(Key key)
    {
        if (Scroller.ScrollableHeight <= 0) return false;
        switch (key)
        {
            case Key.Up: Scroller.LineUp(); break;
            case Key.Down: Scroller.LineDown(); break;
            case Key.PageUp: Scroller.PageUp(); break;
            case Key.PageDown: Scroller.PageDown(); break;
            case Key.Home: Scroller.ScrollToTop(); break;
            case Key.End: Scroller.ScrollToEnd(); break;
            default: return false;
        }
        return true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
