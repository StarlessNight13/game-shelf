using System.ComponentModel;
using System.Windows.Media.Imaging;
using GameShelf.Core.Artwork;

namespace GameShelf.App.Artwork;

/// <summary>One cover tile. The thumbnail is only for browsing; saving always downloads the full image.</summary>
internal sealed class CoverItem(ArtworkCandidate candidate) : INotifyPropertyChanged
{
    private BitmapSource? _thumbnail;
    private bool _failed;
    public event PropertyChangedEventHandler? PropertyChanged;
    public ArtworkCandidate Candidate { get; } = candidate;
    public string Label => $"{(IsWide ? "Hero" : "Cover")} by {Candidate.Author}, {Candidate.Width} × {Candidate.Height}";
    private bool IsWide => Candidate.Width > Candidate.Height;
    public double TileWidth => IsWide ? 280 : 100;
    public double TileHeight => IsWide ? 92 : 150;
    public (int Width, int Height) DecodeSize => IsWide ? (560, 360) : (240, 360);
    public bool Requested { get; set; }
    public BitmapSource? Thumbnail { get => _thumbnail; set { _thumbnail = value; PropertyChanged?.Invoke(this, new(nameof(Thumbnail))); } }
    public bool Failed { get => _failed; set { _failed = value; PropertyChanged?.Invoke(this, new(nameof(Failed))); } }
}

/// <summary>
/// Loads requested thumbnails one at a time, so one of the client's two request slots stays free
/// for the selected cover's full download. Call only from the UI thread.
/// </summary>
internal sealed class CoverThumbnails(ISteamGridDbClient client)
{
    private sealed class Batch
    {
        public CancellationTokenSource Cancel { get; } = new();
        public Queue<CoverItem> Waiting { get; } = new();
        public bool Running { get; set; }
    }
    private Batch _batch = new();

    /// <summary>Drops waiting work and cancels the request in flight; used when the results change.</summary>
    public void Clear()
    {
        _batch.Cancel.Cancel();
        _batch = new();
    }

    public void Request(CoverItem item)
    {
        if (item.Requested) return;
        item.Requested = true;
        _batch.Waiting.Enqueue(item);
        if (!_batch.Running) _ = PumpAsync(_batch);
    }

    private async Task PumpAsync(Batch batch)
    {
        batch.Running = true;
        var token = batch.Cancel.Token;
        while (!token.IsCancellationRequested && batch.Waiting.TryDequeue(out var item))
        {
            try
            {
                var bytes = await client.DownloadAsync(item.Candidate.ThumbnailUrl ?? item.Candidate.ImageUrl, token);
                var image = await Task.Run(() => ArtworkImage.Decode(bytes, item.DecodeSize.Width, item.DecodeSize.Height), token);
                if (!token.IsCancellationRequested) item.Thumbnail = image;
            }
            // A thumbnail is a convenience: any failure leaves a placeholder and the picker keeps working.
            catch (Exception e) when (e is not OutOfMemoryException) { if (!token.IsCancellationRequested) item.Failed = true; }
        }
        batch.Running = false;
    }
}
