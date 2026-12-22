using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Artwork;

namespace GameShelf.App.Settings;

/// <summary>One game in the Artwork page list. Updated in place so selection and focus survive queue progress.</summary>
public sealed class ArtworkRow : INotifyPropertyChanged
{
    internal ArtworkRow(string gameId, ArtworkThumbnails thumbnails) { GameId = gameId; Thumbnails = thumbnails; }
    public string GameId { get; }
    public string Title { get; private set; } = "";
    public string State { get; private set; } = "";
    public string StateText { get; private set; } = "";
    public string Detail { get; private set; } = "";
    public string Glyph { get; private set; } = "";
    public bool IsCaution { get; private set; }
    public bool IsCritical { get; private set; }
    public bool IsReady { get; private set; }
    public bool CanEdit { get; private set; }
    public string EditName => "Edit artwork for " + Title;
    internal ArtworkThumbnails Thumbnails { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    internal event EventHandler? ThumbnailInvalidated;

    internal void InvalidateThumbnail() { Thumbnails.Remove(GameId); ThumbnailInvalidated?.Invoke(this, EventArgs.Empty); }

    /// <param name="fetchable">False when nothing can be fetched, so a waiting game is not presented as queued.</param>
    internal bool Update(ArtworkJobResult result, bool fetchable, bool canEdit)
    {
        var waiting = !fetchable && result.State == "Queued";
        var text = waiting ? "Not fetched" : result.State;
        var detail = waiting ? "Choose artwork yourself with Edit." : OnThisPage(result.Detail);
        if (Title == result.Title && State == result.State && StateText == text && Detail == detail && CanEdit == canEdit) return false;
        Title = result.Title; State = result.State; StateText = text; Detail = detail; CanEdit = canEdit;
        Glyph = waiting ? "\uE738" : State switch
        {
            "Needs review" => "\uE7BA",
            "Failed" => "\uEA39",
            "Queued" => "\uE823",
            "Fetching" => "\uE895",
            "Cancelled" => "\uE711",
            "Missing" => "\uEB9F",
            _ => "\uE73E"
        };
        IsCaution = State == "Needs review"; IsCritical = State == "Failed"; IsReady = State is "Completed" or "Cached";
        PropertyChanged?.Invoke(this, new(null));
        return true;
    }

    /// <summary>Shared messages send people to Settings → Artwork; on that page they are already there.</summary>
    internal static string OnThisPage(string message) => message
        .Replace("check Settings → Artwork", "change the key", StringComparison.Ordinal)
        .Replace("Check the connection in Settings → Artwork.", "Use Change key.", StringComparison.Ordinal)
        .Replace(" in Settings → Artwork", " on this page", StringComparison.Ordinal);

    public override string ToString() => $"{Title}, {StateText}";
}

/// <summary>Bounded least-recently-used memory of decoded list thumbnails. Used on the UI thread.</summary>
internal sealed class ArtworkThumbnails(Func<string, CancellationToken, Task<BitmapSource?>> load, int capacity = 128)
{
    private readonly Dictionary<string, LinkedListNode<(string Id, BitmapSource? Image)>> _items = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Id, BitmapSource? Image)> _order = new();
    private readonly Dictionary<string, int> _versions = new(StringComparer.Ordinal);
    public int Count => _items.Count;
    public bool Contains(string id) => _items.ContainsKey(id);

    public bool TryGet(string id, out BitmapSource? image)
    {
        if (!_items.TryGetValue(id, out var node)) { image = null; return false; }
        _order.Remove(node); _order.AddFirst(node);
        image = node.Value.Image; return true;
    }

    public async Task<BitmapSource?> GetAsync(string id, CancellationToken token)
    {
        if (TryGet(id, out var cached)) return cached;
        var version = _versions.GetValueOrDefault(id);
        BitmapSource? image;
        try { image = await load(id, token); }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { image = null; }
        token.ThrowIfCancellationRequested();
        // A load that started before an invalidation may hold the previous cover; do not remember it.
        if (version == _versions.GetValueOrDefault(id) && !_items.ContainsKey(id))
        {
            _items[id] = _order.AddFirst((id, image));
            while (_items.Count > capacity) { _items.Remove(_order.Last!.Value.Id); _order.RemoveLast(); }
        }
        return image;
    }

    public void Remove(string id)
    {
        _versions[id] = _versions.GetValueOrDefault(id) + 1;
        if (_items.Remove(id, out var node)) _order.Remove(node);
    }
}

/// <summary>Cover thumbnail that follows its (recycled) row: loads while realized and ignores late results.</summary>
public sealed class ArtworkThumbnail : Border
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _placeholder = new()
    {
        Text = "\uEB9F", FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private ArtworkRow? _row;
    private CancellationTokenSource? _work;

    public ArtworkThumbnail()
    {
        Width = 32; Height = 48; CornerRadius = new CornerRadius(3); SnapsToDevicePixels = true;
        SetResourceReference(BackgroundProperty, "SubtleFillColorSecondaryBrush");
        _placeholder.SetResourceReference(TextBlock.FontFamilyProperty, "GlyphFontFamily");
        _placeholder.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var content = new Grid();
        content.Children.Add(_placeholder); content.Children.Add(_image);
        Child = content;
        DataContextChanged += (_, _) => Follow(DataContext as ArtworkRow);
        Loaded += (_, _) => Follow(DataContext as ArtworkRow);
        Unloaded += (_, _) => Follow(null);
    }

    internal ImageSource? Source => _image.Source;

    private void Follow(ArtworkRow? row)
    {
        if (ReferenceEquals(row, _row)) return;
        if (_row is not null) _row.ThumbnailInvalidated -= Reload;
        _row = row;
        if (_row is not null) _row.ThumbnailInvalidated += Reload;
        _image.Source = null;
        Reload(this, EventArgs.Empty);
    }

    private async void Reload(object? sender, EventArgs e)
    {
        _work?.Cancel(); _work = null;
        if (_row is not { } row) { Show(null); return; }
        if (row.Thumbnails.TryGet(row.GameId, out var cached)) { Show(cached); return; }
        var work = _work = new CancellationTokenSource();
        try
        {
            var image = await row.Thumbnails.GetAsync(row.GameId, work.Token);
            if (ReferenceEquals(work, _work) && ReferenceEquals(row, _row)) Show(image);
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(work, _work)) _work = null; work.Dispose(); }
    }

    private void Show(ImageSource? image)
    {
        _image.Source = image;
        _placeholder.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>
/// A page that fills the viewport so its list stays bounded (and virtualized), and scrolls only when the fixed part
/// plus a minimum list no longer fits. The content is a Grid whose first child is the fixed part.
/// </summary>
public sealed class FillScrollViewer : ScrollViewer
{
    public double MinimumFill { get; set; } = 220;

    protected override Size MeasureOverride(Size constraint)
    {
        if (Content is Grid { Children.Count: > 0 } root && root.Children[0] is FrameworkElement top
            && double.IsFinite(constraint.Height) && double.IsFinite(constraint.Width))
        {
            var width = Math.Max(0, constraint.Width - Padding.Left - Padding.Right - SystemParameters.VerticalScrollBarWidth);
            top.Measure(new Size(width, double.PositiveInfinity));
            var height = Math.Max(constraint.Height - Padding.Top - Padding.Bottom, top.DesiredSize.Height + MinimumFill);
            if (!(Math.Abs(root.Height - height) < 0.5)) root.Height = height;
        }
        return base.MeasureOverride(constraint);
    }

    // A nested list swallows the wheel even at its ends; hand it to the page so a small window can still scroll.
    internal void ForwardWheel(ScrollViewer inner, MouseWheelEventArgs e)
    {
        if (ScrollableHeight <= 0 || e.Delta > 0 && inner.VerticalOffset > 0
            || e.Delta < 0 && inner.VerticalOffset < inner.ScrollableHeight) return;
        e.Handled = true;
        ScrollToVerticalOffset(VerticalOffset - e.Delta);
    }
}
