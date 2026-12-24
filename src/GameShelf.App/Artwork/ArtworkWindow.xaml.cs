using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using Microsoft.Win32;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Artwork;

public partial class ArtworkWindow : Window
{
    private sealed record GameItem(GameEntry Game)
    {
        public string Label => $"{Game.Title} · {Game.Platform}";
        public string PlatformSuffix => "  ·  " + Game.Platform;
    }
    /// <summary>A downloaded, not yet saved cover. It carries its own match so a save cannot mix results.</summary>
    private sealed record Pick(byte[] Bytes, BitmapSource Image, ArtworkCandidate Candidate, int? MatchId);
    // Independent lanes: starting new work in a lane supersedes the old one, whose result is then ignored.
    private enum Lane { Saved, Results, Preview, Write }
    private enum Results { NotSearched, Searching, NoMatches, ChooseMatch, LoadingCovers, NoCovers, Covers }

    private readonly ArtworkCache _cache;
    private readonly ISteamGridDbClient _client;
    private readonly ArtworkConnection? _connection;
    private readonly CoverThumbnails _thumbnails;
    private readonly CancellationTokenSource?[] _work = new CancellationTokenSource?[4];
    private readonly ImageBrush _spinePreviewBrush = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
    private bool _ready, _closed, _updating, _dragging;
    private ArtworkFace _resultsFace; // What the online results list: covers, heroes or logos.
    private double _titleScale = 1;
    private Point _dragLastPoint;
    private CachedGameArtwork? _saved;
    private ArtworkFit _fit;
    private ArtworkCrop _crop = ArtworkCrop.Default;
    private Pick? _pick;
    private Results _results;
    private ArtworkRequestException? _requestError;
    private string? _resultsError;

    public event EventHandler? SettingsRequested;
    public event EventHandler<ArtworkChangedEventArgs>? ArtworkChanged;

    private GameEntry? Game => (GamePicker.SelectedItem as GameItem)?.Game;
    private ArtworkFace Face => SpineTab.IsChecked == true ? ArtworkFace.Spine
        : HeroTab.IsChecked == true ? ArtworkFace.Hero : LogoTab.IsChecked == true ? ArtworkFace.Logo : ArtworkFace.Cover;
    private bool Writing => _work[(int)Lane.Write] is not null;
    private CachedArtworkFace? SavedFace => SavedFor(Face);
    private CachedArtworkFace? SavedFor(ArtworkFace face) => face switch
    { ArtworkFace.Cover => _saved?.Cover, ArtworkFace.Spine => _saved?.Spine, ArtworkFace.Hero => _saved?.Hero, _ => _saved?.Logo };
    /// <summary>Heroes and logos: chosen separately from the case, shown only by Dock and never cropped here.</summary>
    private bool IsDockFace => Face is ArtworkFace.Hero or ArtworkFace.Logo;
    /// <summary>The face whose remote image can be downloaded again; spines come from the cover.</summary>
    private ArtworkFace RemoteFace => IsDockFace ? Face : ArtworkFace.Cover;
    private ArtworkSelection? RemoteSelection => SavedFor(RemoteFace)?.Selection;
    private bool HasCustomSpine => _saved?.Spine is { Selection.Origin: not ArtworkOrigin.Derived };
    private bool Downloading => _work[(int)Lane.Preview] is not null;
    private ArtworkFit SavedFit => SavedFace?.Selection.Fit ?? ArtworkFit.CenterCrop;
    private ArtworkCrop SavedCrop => SavedFace?.Selection.Crop ?? ArtworkCrop.Default;
    // While a cover downloads, the fit choice belongs to that cover and must not be applied to the saved one.
    private bool FitPending => _pick is null && !Downloading && SavedFace is { } saved && saved.Selection.Fit != _fit;
    private bool CropPending => _pick is null && !Downloading && Face == ArtworkFace.Spine && SavedFace is not null
        && _fit == ArtworkFit.CenterCrop && !_crop.RoughlyEquals(SavedCrop);
    internal ArtworkCrop CurrentCrop => _crop;

    public ArtworkWindow(IReadOnlyList<GameEntry> games, ArtworkCache cache, ISteamGridDbClient client, string? gameId = null,
        ArtworkFace face = ArtworkFace.Cover)
    {
        _cache = cache; _client = client; _connection = client as ArtworkConnection;
        _thumbnails = new(client);
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        SpineCropSurface.Fill = _spinePreviewBrush;
        (face switch { ArtworkFace.Spine => SpineTab, ArtworkFace.Hero => HeroTab, ArtworkFace.Logo => LogoTab, _ => CoverTab }).IsChecked = true;
        _resultsFace = RemoteFace;
        var items = games.Select(game => new GameItem(game)).ToArray();
        GamePicker.ItemsSource = items;
        if (_connection is not null) _connection.Changed += Connection_Changed;
        Deactivated += (_, _) => EndDrag();
        Closed += (_, _) =>
        {
            _closed = true;
            EndDrag();
            _spinePreviewBrush.ImageSource = null;
            SpineBackdropImage.Source = null;
            foreach (var work in _work) work?.Cancel();
            _thumbnails.Clear();
            if (_connection is not null) _connection.Changed -= Connection_Changed;
        };
        _ready = true;
        Connection_Changed(this, EventArgs.Empty);
        // Only the local cache is read here; no request is made until Search.
        GamePicker.SelectedIndex = items.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(items, item => item.Game.Id == gameId));
    }

    /// <summary>Previews titles in the font and size the Shelf uses.</summary>
    internal void SetTitleFont(string? name, double sizePercent)
    {
        PlaceholderTitle.FontFamily = SpinePreviewTitle.FontFamily = GameTitleFont.Resolve(name, GameTitleFont.ShelfDefault);
        _titleScale = sizePercent / 100;
        SpinePreviewTitle.FontSize = GameTitleFont.ShelfSpineSize * _titleScale;
        Render();
    }

    private async Task RunAsync(Lane lane, string working, Func<CancellationToken, Task> action)
    {
        if (_closed) return;
        Supersede(lane);
        using var operation = new CancellationTokenSource();
        _work[(int)lane] = operation;
        bool Current() => !_closed && ReferenceEquals(_work[(int)lane], operation);
        Report(working);
        Render();
        try { await action(operation.Token); }
        catch (OperationCanceledException) { if (Current()) Fail(lane, "Cancelled. Your saved artwork is retained.", cancelled: true); }
        catch (ArtworkRequestException e) { if (Current()) Fail(lane, e.Message, e); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException or NotSupportedException)
        { if (Current()) Fail(lane, "The image or artwork cache could not be read or saved. Check the file format and storage permissions. Existing selections are retained."); }
        finally
        {
            if (Current()) { _work[(int)lane] = null; Render(); }
        }
    }

    private void Supersede(Lane lane)
    {
        var previous = _work[(int)lane];
        _work[(int)lane] = null;
        previous?.Cancel();
    }

    private void Report(string message, bool warning = false)
    {
        Status.Text = message;
        StatusGlyph.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Fail(Lane lane, string message, ArtworkRequestException? error = null, bool cancelled = false)
    {
        Report(message, !cancelled);
        if (lane == Lane.Results)
        {
            _results = Matches.Items.Count > 0 ? Results.ChooseMatch : Results.NotSearched;
            _updating = true; Matches.SelectedIndex = -1; _updating = false; // So the same match can be picked again.
            if (!cancelled) { _requestError = error; _resultsError = message; }
        }
        // A failed or cancelled download leaves no half-chosen tile behind.
        if (lane == Lane.Preview) { _fit = SavedFit; _crop = SavedCrop; Covers.SelectedIndex = -1; }
    }

    private void ClearPick()
    {
        EndDrag();
        if (_pick is not null || Downloading) { _fit = SavedFit; _crop = SavedCrop; } // A fit/crop chosen for a dropped cover goes with it.
        Supersede(Lane.Preview);
        _pick = null;
        Covers.SelectedIndex = -1;
    }

    private void ClearCovers()
    {
        ClearPick();
        _thumbnails.Clear();
        Covers.ItemsSource = null;
        _requestError = null; _resultsError = null;
    }

    private void SetMatches(IReadOnlyList<ArtworkGame>? matches, ArtworkGame? selected = null)
    {
        _updating = true;
        Matches.ItemsSource = matches;
        Matches.SelectedItem = selected;
        _updating = false;
    }

    private async void Game_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        EndDrag();
        Supersede(Lane.Saved); Supersede(Lane.Results);
        ClearCovers(); SetMatches(null);
        _results = Results.NotSearched;
        _saved = null; _fit = ArtworkFit.CenterCrop; _crop = ArtworkCrop.Default;
        SearchTerm.Text = Game?.Title ?? "";
        Report("");
        if (Game is null) Render();
        else await ShowSavedAsync();
    }

    private async void Face_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || Game is null) return;
        EndDrag();
        ClearPick();
        var listed = RemoteFace;
        var match = listed != _resultsFace ? Matches.SelectedItem as ArtworkGame : null;
        _resultsFace = listed;
        if (match is not null)
        {
            // The listed images are the wrong shape for this face; list the same match again.
            Supersede(Lane.Results);
            ClearCovers();
            _results = Results.LoadingCovers;
        }
        _fit = SavedFace?.Selection.Fit ?? ArtworkFit.CenterCrop;
        _crop = SavedCrop;
        await ShowSavedAsync();
        // Another tab, match or game may have been chosen while the cache was read.
        if (match is null || _closed || _resultsFace != listed || _results != Results.LoadingCovers
            || _work[(int)Lane.Results] is not null || !ReferenceEquals(Matches.SelectedItem, match)) return;
        await RunAsync(Lane.Results, LoadingMessage, token => LoadCoversAsync(match, token));
    }

    private Task ShowSavedAsync()
    {
        var gameId = Game!.Id;
        return RunAsync(Lane.Saved, "Reading cached artwork…", async token =>
        {
            var saved = await _cache.LoadAsync(gameId, token);
            token.ThrowIfCancellationRequested();
            _saved = saved;
            _fit = SavedFace?.Selection.Fit ?? ArtworkFit.CenterCrop;
            _crop = SavedCrop;
            if (saved.HasError) Report("Some cached artwork could not be read. Unreadable data was preserved.", warning: true);
            else Report("");
        });
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();
    private async void SearchTerm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SearchAsync();
    }

    private async Task SearchAsync()
    {
        if (Game is null || Writing) return;
        var term = SearchTerm.Text;
        Supersede(Lane.Results);
        ClearCovers(); SetMatches(null);
        _results = Results.Searching;
        await RunAsync(Lane.Results, "Searching SteamGridDB…", async token =>
        {
            var matches = await _client.SearchAsync(term, token);
            token.ThrowIfCancellationRequested();
            var match = ArtworkMatcher.Match(term, matches);
            SetMatches(matches, match);
            if (match is not null) await LoadCoversAsync(match, token);
            else if (matches.Count == 0) { _results = Results.NoMatches; Report("No matches. Try another title."); }
            else { _results = Results.ChooseMatch; Report("Choose the matching game to see its images."); }
        });
    }

    private async void Match_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _updating || Matches.SelectedItem is not ArtworkGame match) return;
        Supersede(Lane.Results);
        ClearCovers();
        _results = Results.LoadingCovers;
        await RunAsync(Lane.Results, LoadingMessage, token => LoadCoversAsync(match, token));
    }

    private static string Noun(ArtworkFace face) => face switch { ArtworkFace.Hero => "hero", ArtworkFace.Logo => "logo", _ => "cover" };
    private static string Nouns(ArtworkFace face) => face switch { ArtworkFace.Hero => "heroes", ArtworkFace.Logo => "logos", _ => "covers" };
    private static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];
    private string LoadingMessage => _resultsFace == ArtworkFace.Cover ? "Loading portrait covers…" : $"Loading {Nouns(_resultsFace)}…";

    private async Task LoadCoversAsync(ArtworkGame match, CancellationToken token)
    {
        _results = Results.LoadingCovers;
        Render();
        var listed = _resultsFace;
        var covers = await (listed switch
        {
            ArtworkFace.Hero => _client.GetHeroesAsync(match.Id, token),
            ArtworkFace.Logo => _client.GetLogosAsync(match.Id, token),
            _ => _client.GetPortraitsAsync(match.Id, token)
        });
        token.ThrowIfCancellationRequested();
        Covers.ItemsSource = covers.Select(candidate => new CoverItem(candidate, listed)).ToArray();
        _results = covers.Count == 0 ? Results.NoCovers : Results.Covers;
        Report(covers.Count == 0 ? $"No supported {(listed == ArtworkFace.Cover ? "portrait covers" : Nouns(listed))} for this match."
            : $"{covers.Count} {(covers.Count == 1 ? Noun(listed) : Nouns(listed))} for {match.Name}.");
        // A new set of the same size changes no scroll extent, so ScrollChanged alone would leave it blank.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ShowFirstCovers);
    }

    private void ShowFirstCovers()
    {
        if (_closed) return;
        Covers.UpdateLayout();
        if (FindScrollViewer(Covers) is not { } viewer) return; // Not laid out yet: the first ScrollChanged follows.
        viewer.ScrollToTop();
        viewer.UpdateLayout();
        RequestThumbnails(viewer);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScrollViewer(child)) is { } viewer) return viewer;
        }
        return null;
    }

    private void Covers_Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is ScrollViewer viewer) RequestThumbnails(viewer);
    }

    /// <summary>Requests thumbnails for the tiles inside (or one row beyond) the visible area.</summary>
    private void RequestThumbnails(ScrollViewer viewer)
    {
        if (viewer.ViewportHeight <= 0) return;
        for (var i = 0; i < Covers.Items.Count; i++)
        {
            if (Covers.Items[i] is not CoverItem { Requested: false } item
                || Covers.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem tile || !tile.IsDescendantOf(viewer)) continue;
            var top = tile.TransformToAncestor(viewer).Transform(default).Y;
            if (tile.ActualHeight > 0 && top < viewer.ViewportHeight + tile.ActualHeight && top + tile.ActualHeight > 0) _thumbnails.Request(item);
        }
    }

    private async void Cover_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        var abandoned = _pick is not null || Downloading;
        Supersede(Lane.Preview);
        _pick = null;
        if (Covers.SelectedItem is not CoverItem item)
        {
            if (abandoned) { _fit = SavedFit; _crop = SavedCrop; }
            Render(); return;
        }
        var matchId = (Matches.SelectedItem as ArtworkGame)?.Id;
        var listed = _resultsFace;
        await RunAsync(Lane.Preview, $"Downloading the selected {Noun(listed)}…", async token =>
        {
            var bytes = await _client.DownloadAsync(item.Candidate.ImageUrl, token);
            var image = await Task.Run(() => listed == ArtworkFace.Hero ? ArtworkImage.DecodeHero(bytes, ArtworkDecodeTarget.MaximumWidth, ArtworkDecodeTarget.MaximumHeight)
                : ArtworkImage.Decode(bytes), token);
            token.ThrowIfCancellationRequested();
            _pick = new(bytes, image, item.Candidate, matchId);
            _crop = ArtworkCrop.Default;
            Report("Preview ready. Nothing is saved yet.");
        });
    }

    private void Covers_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Covers.SelectedIndex < 0) return;
        e.Handled = true; // Escape discards the pick before it can close the window.
        ClearPick();
        Render();
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        EndDrag();
        if (_pick is not null) ClearPick();
        else { _fit = SavedFit; _crop = SavedCrop; }
        Report("");
        Render();
    }

    private void Fit_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating) return;
        _fit = FitChoice.IsChecked == true ? ArtworkFit.Fit : ArtworkFit.CenterCrop;
        if (StatusGlyph.Visibility != Visibility.Visible) Report(""); // An earlier "saved" message no longer describes the preview.
        Render();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Game is not { } game || Writing) return;
        EndDrag();
        if (_pick is { } dockPick && IsDockFace)
        {
            var face = Face;
            await RunAsync(Lane.Write, $"Saving {Noun(face)}…", async token =>
            {
                await _cache.SaveAsync(game.Id, face, dockPick.Bytes, face == ArtworkFace.Logo ? ArtworkFit.Fit : ArtworkFit.CenterCrop,
                    dockPick.Candidate, token, dockPick.MatchId);
                await ReloadAsync(game.Id);
                Report($"{Capital(Noun(face))} saved. The Dock shows it instead of the {(face == ArtworkFace.Logo ? "title text" : "cover")}; the Shelf is unchanged.");
            });
        }
        else if (_pick is { } pick)
        {
            // From the Spine view the derived spine always fills, so the cover keeps its own saved fit.
            var fit = Face == ArtworkFace.Cover ? _fit : _saved?.Cover?.Selection.Fit ?? ArtworkFit.CenterCrop;
            var derivedSpineCrop = Face == ArtworkFace.Spine && !HasCustomSpine ? _crop.NormalizeOrNull() : null;
            await RunAsync(Lane.Write, "Saving cover…", async token =>
            {
                // A provider cover chosen on the spine page becomes a derived spine; custom spines use local import.
                await _cache.SaveAsync(game.Id, ArtworkFace.Cover, pick.Bytes, fit, pick.Candidate, token, pick.MatchId, derivedSpineCrop: derivedSpineCrop);
                await ReloadAsync(game.Id);
                Report("Cover and derived spine saved. Independent custom spines are retained; both faces work offline.");
            });
        }
        else if (FitPending || CropPending)
        {
            var face = Face; var fit = _fit; var crop = _crop;
            var fitChanged = FitPending; var cropChanged = CropPending;
            var saveCrop = fit == ArtworkFit.CenterCrop && cropChanged;
            await RunAsync(Lane.Write, saveCrop ? (fitChanged ? "Saving fit and crop…" : "Saving spine crop…") : "Saving image fit…", async token =>
            {
                if (saveCrop) await _cache.SetPresentationAsync(game.Id, face, fit, crop.NormalizeOrNull(), token);
                else await _cache.SetFitAsync(game.Id, face, fit, token);
                await ReloadAsync(game.Id);
                Report(fitChanged && cropChanged ? "Spine fit and crop saved." : cropChanged ? "Spine crop saved." : "Image fit saved for this face.");
            });
        }
    }

    /// <summary>Shows what a finished write left in the cache and tells the shelf.</summary>
    private async Task ReloadAsync(string gameId)
    {
        var saved = await _cache.LoadAsync(gameId, CancellationToken.None);
        ArtworkChanged?.Invoke(this, new(gameId));
        if (_closed || Game?.Id != gameId) return;
        ClearPick();
        _saved = saved;
        _fit = SavedFace?.Selection.Fit ?? ArtworkFit.CenterCrop;
        _crop = SavedCrop;
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (Game is not { } game || Writing) return;
        EndDrag();
        var face = Face; var fit = face == ArtworkFace.Logo ? ArtworkFit.Fit : _fit;
        var picker = new OpenFileDialog { Title = "Choose an image you have permission to use", Filter = "PNG or JPEG (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        await RunAsync(Lane.Write, "Validating and saving local image…", async token =>
        {
            var bytes = await Task.Run(() => ArtworkCache.ReadImageAsync(picker.FileName, token), token);
            await _cache.SaveAsync(game.Id, face, bytes, fit, cancellationToken: token);
            await ReloadAsync(game.Id);
            Report("Local image saved. No network request was made.");
        });
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var face = RemoteFace;
        var selection = RemoteSelection;
        if (Game is not { } game || Writing || selection?.ImageUrl is null || selection.GridId is null) return;
        EndDrag();
        await RunAsync(Lane.Write, $"Refreshing saved {Noun(face)}…", async token =>
        {
            var url = new Uri(selection.ImageUrl);
            var bytes = await _client.DownloadAsync(url, token);
            await _cache.SaveAsync(game.Id, face, bytes, selection.Fit,
                new(selection.GridId.Value, url, 0, 0, selection.Author ?? "Unknown"), token, selection.GameId);
            await ReloadAsync(game.Id);
            Report($"Saved {Noun(face)} refreshed. Offline cache updated.");
        });
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (Game is not { } game || Writing) return;
        EndDrag();
        var face = Face;
        await RunAsync(Lane.Write, "Resetting artwork…", async token =>
        {
            await _cache.ResetAsync(game.Id, face, token);
            await ReloadAsync(game.Id);
            Report(face == ArtworkFace.Hero ? "Hero removed. The Dock shows the cover again."
                : face == ArtworkFace.Logo ? "Logo removed. The Dock shows the title text again."
                : "This face was reset. Its placeholder or explicit sample image is shown on the shelf.");
        });
    }

    private (bool Spine, BitmapSource? Image, bool Derived, ArtworkFit Fit, ArtworkCrop Crop, bool CanCropSpine) GetPreviewState()
    {
        var saved = SavedFace;
        // A custom spine is never replaced by a picked cover, so show the cover face that will be saved.
        var spine = Face == ArtworkFace.Spine && !(_pick is not null && HasCustomSpine);
        var image = _pick?.Image ?? saved?.Image;
        var derived = spine && (_pick is not null || saved?.Selection.Origin == ArtworkOrigin.Derived);
        var fit = Face == ArtworkFace.Logo ? ArtworkFit.Fit : _pick is null ? (Downloading ? SavedFit : _fit) : spine ? ArtworkFit.CenterCrop
            : Face switch
            {
                ArtworkFace.Cover => _fit,
                ArtworkFace.Hero => ArtworkFit.CenterCrop,
                _ => _saved?.Cover?.Selection.Fit ?? ArtworkFit.CenterCrop
            };
        var crop = spine && !Downloading ? _crop : SavedCrop;
        var canCropSpine = spine && image is not null && !Downloading && fit == ArtworkFit.CenterCrop;
        return (spine, image, derived, fit, crop, canCropSpine);
    }

    internal bool ApplySpinePan(double deltaX, double deltaY)
    {
        if (Writing) return false;
        var state = GetPreviewState();
        if (!state.CanCropSpine || state.Image is null) return false;
        var (width, height) = ArtworkCropRenderer.GetImageDimensions(state.Image);
        var next = _crop.PanBy(deltaX, deltaY, width, height, ShelfMetrics.SpineInnerWidth, ShelfMetrics.CaseInnerHeight);
        if (Math.Abs(next.OffsetX - _crop.OffsetX) <= 1e-6 && Math.Abs(next.OffsetY - _crop.OffsetY) <= 1e-6 && Math.Abs(next.Zoom - _crop.Zoom) <= 1e-6)
            return false;
        _crop = next;
        if (StatusGlyph.Visibility != Visibility.Visible) Report("");
        RenderPreview();
        RenderControls();
        return true;
    }

    internal bool ApplySpineZoom(double newZoom)
    {
        if (Writing) return false;
        var state = GetPreviewState();
        if (!state.CanCropSpine || state.Image is null) return false;
        var (width, height) = ArtworkCropRenderer.GetImageDimensions(state.Image);
        var next = _crop.WithZoom(newZoom, width, height, ShelfMetrics.SpineInnerWidth, ShelfMetrics.CaseInnerHeight);
        if (Math.Abs(next.OffsetX - _crop.OffsetX) <= 1e-6 && Math.Abs(next.OffsetY - _crop.OffsetY) <= 1e-6 && Math.Abs(next.Zoom - _crop.Zoom) <= 1e-6)
            return false;
        _crop = next;
        if (StatusGlyph.Visibility != Visibility.Visible) Report("");
        RenderPreview();
        RenderControls();
        return true;
    }

    private void EndDrag()
    {
        if (!_dragging && !PreviewStage.IsMouseCaptured) return;
        _dragging = false;
        if (PreviewStage.IsMouseCaptured) PreviewStage.ReleaseMouseCapture();
    }

    private void PreviewStage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Writing || !GetPreviewState().CanCropSpine) return;
        PreviewStage.Focus();
        _dragging = true;
        _dragLastPoint = e.GetPosition(PreviewStage);
        PreviewStage.CaptureMouse();
        e.Handled = true;
    }

    private void PreviewStage_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        if (Mouse.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        var current = e.GetPosition(PreviewStage);
        var deltaX = current.X - _dragLastPoint.X;
        var deltaY = current.Y - _dragLastPoint.Y;
        _dragLastPoint = current;
        ApplySpinePan(deltaX, deltaY);
    }

    private void PreviewStage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndDrag();
    private void PreviewStage_LostMouseCapture(object sender, MouseEventArgs e) => _dragging = false;

    private void PreviewStage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Writing || !GetPreviewState().CanCropSpine) return;
        ApplySpineZoom(_crop.Zoom + e.Delta / 120.0 * 0.15);
        e.Handled = true;
    }

    private void PreviewStage_KeyDown(object sender, KeyEventArgs e)
    {
        if (Writing) return;
        var state = GetPreviewState();
        if (!state.CanCropSpine || state.Image is null) return;
        var layout = ArtworkCropRenderer.ComputeSpineLayout(state.Image, _crop);
        var fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var stepX = fine ? Math.Max(1.0, layout.OverhangX * 0.01) : Math.Max(8.0, layout.OverhangX * 0.05);
        var stepY = fine ? Math.Max(1.0, layout.OverhangY * 0.01) : Math.Max(8.0, layout.OverhangY * 0.05);
        switch (e.Key)
        {
            case Key.Left: ApplySpinePan(stepX, 0); e.Handled = true; break;
            case Key.Right: ApplySpinePan(-stepX, 0); e.Handled = true; break;
            case Key.Up: ApplySpinePan(0, stepY); e.Handled = true; break;
            case Key.Down: ApplySpinePan(0, -stepY); e.Handled = true; break;
            case Key.Add:
            case Key.OemPlus: ApplySpineZoom(_crop.Zoom + (fine ? 0.05 : 0.15)); e.Handled = true; break;
            case Key.Subtract:
            case Key.OemMinus: ApplySpineZoom(_crop.Zoom - (fine ? 0.05 : 0.15)); e.Handled = true; break;
            case Key.D0:
            case Key.NumPad0:
            case Key.Home:
                ResetCrop_Click(sender, e);
                e.Handled = true;
                break;
        }
    }

    private void SpineZoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _updating) return;
        ApplySpineZoom(SpineZoomSlider.Value);
    }

    private void ResetCrop_Click(object sender, RoutedEventArgs e)
    {
        if (Writing || !GetPreviewState().CanCropSpine || _crop.IsDefault) return;
        _crop = ArtworkCrop.Default;
        if (StatusGlyph.Visibility != Visibility.Visible) Report("");
        RenderPreview();
        RenderControls();
    }

    private void Render()
    {
        if (!_ready || _closed) return;
        RenderPreview();
        RenderResults();
        RenderControls();
    }

    private void RenderPreview()
    {
        var game = Game;
        var saved = SavedFace;
        var (spine, image, derived, fit, crop, canCropSpine) = GetPreviewState();

        PreviewFace.Width = spine ? ShelfMetrics.SpineWidth : ShelfMetrics.CoverWidth;
        // Heroes and logos are shown whole at their own shape; the Dock crops a hero to each slot as the slot changes size.
        PreviewFace.Height = !IsDockFace ? ShelfMetrics.CaseHeight
            : Math.Min(ShelfMetrics.CaseHeight, ShelfMetrics.CoverWidth * (image is null ? 620.0 / 1920 : (double)image.PixelHeight / image.PixelWidth));
        PlaceholderTitle.FontSize = (IsDockFace ? 18 : GameTitleFont.ShelfCoverSize) * _titleScale;
        Tint.Background = image is null && game is not null ? new GameCasePresentation(game).Tint : null;
        ArtworkPreview.Source = image;
        ArtworkPreview.Stretch = fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
        if (canCropSpine && image is not null)
        {
            var layout = ArtworkCropRenderer.ComputeSpineLayout(image, crop);
            ArtworkCropRenderer.ApplyToSpineBrush(_spinePreviewBrush, image, crop);
            SpineCropSurface.Visibility = Visibility.Visible;
            ArtworkPreview.Visibility = Visibility.Collapsed;
            SpineBackdropHost.Visibility = Visibility.Visible;
            SpineBackdropImage.Source = image;
            SpineBackdropImage.Width = layout.ScaledWidth;
            SpineBackdropImage.Height = layout.ScaledHeight;
            Canvas.SetLeft(SpineBackdropImage, (ShelfMetrics.CoverWidth - ShelfMetrics.SpineInnerWidth) * 0.5 + layout.ImageLeft);
            Canvas.SetTop(SpineBackdropImage, ShelfMetrics.CaseBorderThickness + layout.ImageTop);
            SpineCropFrame.Visibility = Visibility.Visible;
            PreviewStage.Focusable = true;
            PreviewStage.Cursor = layout.CanPanX && layout.CanPanY ? Cursors.SizeAll
                : layout.CanPanX ? Cursors.SizeWE
                : layout.CanPanY ? Cursors.SizeNS
                : Cursors.Arrow;
            System.Windows.Automation.AutomationProperties.SetName(PreviewStage, "Spine crop preview");
            System.Windows.Automation.AutomationProperties.SetHelpText(PreviewStage,
                "Drag or use arrow keys to position the spine. Use the mouse wheel or plus and minus keys to zoom, and Home or 0 to reset.");
        }
        else
        {
            ArtworkPreview.Visibility = Visibility.Visible;
            SpineCropSurface.Visibility = Visibility.Collapsed;
            SpineBackdropHost.Visibility = Visibility.Collapsed;
            SpineBackdropImage.Source = null;
            SpineCropFrame.Visibility = Visibility.Collapsed;
            PreviewStage.Focusable = false;
            PreviewStage.Cursor = null;
            System.Windows.Automation.AutomationProperties.SetName(PreviewStage, "");
            System.Windows.Automation.AutomationProperties.SetHelpText(PreviewStage, "");
        }
        PlaceholderTitle.Text = game?.Title;
        PlaceholderTitle.Visibility = !spine && image is null ? Visibility.Visible : Visibility.Collapsed;
        SpineShade.Visibility = derived ? Visibility.Visible : Visibility.Collapsed;
        SpinePreviewTitle.Text = game?.Title;
        SpinePreviewTitle.Visibility = spine && (derived || image is null) ? Visibility.Visible : Visibility.Collapsed;

        var (badge, brush) = _pick is not null ? ("Unsaved preview", "StatusCautionBrush")
            : FitPending && CropPending ? ("Unsaved changes", "StatusCautionBrush")
            : CropPending ? ("Unsaved crop", "StatusCautionBrush")
            : FitPending ? ("Unsaved fit", "StatusCautionBrush")
            : saved is not null ? (IsDockFace ? "Used in the Dock" : "On the shelf now", "StatusSuccessBrush")
            : ("No saved image", "StatusNeutralBrush");
        BadgeText.Text = badge;
        BadgeDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brush);
        DiscardButton.Visibility = _pick is not null || FitPending || CropPending ? Visibility.Visible : Visibility.Collapsed;

        string source, detail; string? address;
        if (_pick is { } pick)
        {
            source = $"SteamGridDB · by {pick.Candidate.Author}";
            detail = Face != ArtworkFace.Spine ? $"{pick.Candidate.Width} × {pick.Candidate.Height}"
                : HasCustomSpine ? "Cover face only. Custom spine is kept." : "Spine is derived from this cover.";
            address = $"{(IsDockFace ? Face.ToString() : "Grid")} #{pick.Candidate.Id}\n{pick.Candidate.ImageUrl}";
        }
        else if (saved is not null)
        {
            var selection = saved.Selection;
            var remote = selection.Source == "SteamGridDB";
            source = remote ? $"SteamGridDB · by {selection.Author}" : "Saved local image";
            detail = selection.Origin == ArtworkOrigin.Derived ? "Spine derived from the cover" : "Saved for this game";
            address = remote ? $"{(IsDockFace ? Face.ToString() : "Grid")} #{selection.GridId}\n{selection.ImageUrl}" : null;
        }
        else
        {
            source = "Nothing saved";
            detail = game is null ? "" : Face == ArtworkFace.Hero ? "The Dock shows the cover."
                : Face == ArtworkFace.Logo ? "The Dock shows the title text." : "The shelf shows a placeholder.";
            address = null;
        }
        Attribution.Text = source;
        AttributionDetail.Text = detail;
        SourceCaption.ToolTip = Attribution.ToolTip = address;
        // Focusable only when there is more to tell, so keyboard users can reach the grid number and address.
        Attribution.Focusable = address is not null;
        System.Windows.Automation.AutomationProperties.SetHelpText(Attribution, address ?? "");
    }

    private void RenderResults()
    {
        var (noun, nouns) = (Noun(_resultsFace), Nouns(_resultsFace));
        MatchCaption.Text = $"{Capital(nouns)} for";
        System.Windows.Automation.AutomationProperties.SetName(Covers, _resultsFace == ArtworkFace.Cover ? "Portrait covers" : Capital(nouns));
        MatchRow.Visibility = Matches.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MatchPrompt.Visibility = Matches.SelectedItem is null ? Visibility.Visible : Visibility.Collapsed;
        var showCovers = _results == Results.Covers;
        Covers.Visibility = showCovers ? Visibility.Visible : Visibility.Collapsed;
        StatePanel.Visibility = showCovers ? Visibility.Collapsed : Visibility.Visible;
        if (showCovers) return;

        var blocked = _connection is { CanRequest: false, IsTesting: false };
        var (glyph, title, detail, settings) = _results switch
        {
            Results.Searching => ("\uE721", "Searching SteamGridDB…", "", false),
            Results.LoadingCovers => ("\uEB9F", $"Loading {nouns}…", "", false),
            _ when blocked && _connection!.State == ArtworkConnectionState.NotConfigured =>
                ("\uE8D7", "Add a SteamGridDB key", "Online images need a key. Local images work without one.", true),
            _ when blocked => ("\uEA39", "SteamGridDB connection failed", _connection!.Status, true),
            _ when _requestError?.Failure == ArtworkFailure.RateLimit => ("\uE823", "Too many requests",
                _requestError.RetryAfter is { } retry ? $"SteamGridDB is rate limiting. Try again after {retry.ToLocalTime():t}." : _resultsError!, false),
            _ when _requestError?.Failure == ArtworkFailure.Authentication => ("\uEA39", "SteamGridDB connection failed", _resultsError!, true),
            _ when _resultsError is not null => ("\uE783", "The request did not work", _resultsError, false),
            Results.NoMatches => ("\uE721", "No matches", "Try a shorter or different title.", false),
            Results.ChooseMatch => ("\uE897", "Choose the matching game", $"Pick it under “{Capital(nouns)} for” to see its {nouns}.", false),
            Results.NoCovers => ("\uEB9F", _resultsFace == ArtworkFace.Cover ? "No portrait covers" : $"No {nouns}", "Try another match, or choose an image from this PC.", false),
            _ => ("\uEB9F", $"Find a {noun}", "Search SteamGridDB, or choose an image from this PC.", false)
        };
        StateGlyph.Text = glyph;
        StateTitle.Text = title;
        StateDetail.Text = detail;
        StateDetail.Visibility = detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        OpenSettings.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderControls()
    {
        var hasGame = Game is not null;
        var free = !Writing;
        var loaded = hasGame && free && _work[(int)Lane.Saved] is null;
        GamePicker.IsEnabled = CoverTab.IsEnabled = SpineTab.IsEnabled = HeroTab.IsEnabled = LogoTab.IsEnabled = Matches.IsEnabled = Covers.IsEnabled = free;
        SearchPanel.IsEnabled = ImportButton.IsEnabled = MoreButton.IsEnabled = ResetButton.IsEnabled = hasGame && free;
        RefreshArtwork.IsEnabled = loaded && RemoteSelection?.ImageUrl is not null;
        RefreshArtwork.Header = $"Refresh saved {Noun(RemoteFace)}";

        var (spine, image, _, fit, crop, canCropSpine) = GetPreviewState();
        var derivedPick = _pick is not null && Face == ArtworkFace.Spine;
        _updating = true;
        var showFit = derivedPick ? ArtworkFit.CenterCrop : Face == ArtworkFace.Logo ? ArtworkFit.Fit : _fit;
        FitChoice.IsChecked = showFit == ArtworkFit.Fit;
        FillChoice.IsChecked = showFit == ArtworkFit.CenterCrop;
        SpineZoomSlider.Value = crop.Zoom;
        _updating = false;
        FillChoice.IsEnabled = FitChoice.IsEnabled = loaded && !derivedPick && !IsDockFace && (_pick is not null || SavedFace is not null);

        SpineCropBar.Visibility = spine && image is not null ? Visibility.Visible : Visibility.Collapsed;
        SpineZoomValue.Text = $"{Math.Round(crop.Zoom * 100):0}%";
        SpineZoomSlider.IsEnabled = loaded && canCropSpine;
        ResetCropButton.IsEnabled = loaded && canCropSpine && !crop.IsDefault;

        if (derivedPick)
        {
            FitNote.Text = "Derived spine · drag to crop.";
            FitNote.Visibility = Visibility.Visible;
        }
        else if (spine && image is not null && fit == ArtworkFit.CenterCrop)
        {
            FitNote.Text = "Drag preview to position.";
            FitNote.Visibility = Visibility.Visible;
        }
        else if (spine && image is not null && fit == ArtworkFit.Fit)
        {
            FitNote.Text = "Switch to Fill to crop.";
            FitNote.Visibility = Visibility.Visible;
        }
        else if (IsDockFace)
        {
            FitNote.Text = Face == ArtworkFace.Logo ? "Always shown whole." : "Always fills the Dock.";
            FitNote.Visibility = Visibility.Visible;
        }
        else
        {
            FitNote.Visibility = Visibility.Collapsed;
        }

        SaveButton.Content = _pick is not null
            ? Face != ArtworkFace.Spine ? $"Save {Noun(Face)}" : HasCustomSpine ? "Save cover, keep custom spine" : "Save cover and derived spine"
            : FitPending && CropPending ? "Apply changes"
            : CropPending ? "Apply crop"
            : FitPending ? "Apply fit"
            : "Save";
        SaveButton.IsEnabled = loaded && (_pick is not null || FitPending || CropPending);

        var busy = _work.Any(work => work is not null);
        CancelWork.IsEnabled = busy;
        BusyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyBar.IsIndeterminate = busy;
    }

    private void Connection_Changed(object? sender, EventArgs e)
    {
        SettingsLink.ToolTip = "Open artwork settings\n" + (_connection?.Status ?? "Uses the shared artwork connection.");
        if (_connection?.CanRequest == true && _requestError?.Failure == ArtworkFailure.Authentication) { _requestError = null; _resultsError = null; }
        Render();
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        MoreMenu.PlacementTarget = MoreButton;
        MoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        MoreMenu.IsOpen = true;
    }
    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
    private void Cancel_Click(object sender, RoutedEventArgs e) { foreach (var work in _work) work?.Cancel(); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
