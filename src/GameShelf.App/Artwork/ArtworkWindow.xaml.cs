using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameShelf.App.Presentation;
using Microsoft.Win32;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Artwork;

public partial class ArtworkWindow : Window
{
    private sealed record GameItem(GameEntry Game)
    { public string Label => $"{Game.Title} · {Game.Platform}"; }
    private sealed record CandidateItem(ArtworkCandidate Candidate)
    { public string Label => $"#{Candidate.Id} · {Candidate.Width} × {Candidate.Height} · {Candidate.Author}"; }
    private readonly ArtworkCache _cache;
    private readonly ISteamGridDbClient _client;
    private readonly ArtworkConnection? _connection;
    public event EventHandler? SettingsRequested;
    private CancellationTokenSource? _operation;
    private bool _ready, _closed;
    private byte[]? _previewBytes;
    private ArtworkCandidate? _previewCandidate;
    private CachedGameArtwork? _saved;
    private GameEntry? Game => (GamePicker.SelectedItem as GameItem)?.Game;
    private ArtworkFace Face => FacePicker.SelectedIndex == 1 ? ArtworkFace.Spine : ArtworkFace.Cover;
    private ArtworkFit Fit => FitImage.IsChecked == true ? ArtworkFit.Fit : ArtworkFit.CenterCrop;
    public event EventHandler<ArtworkChangedEventArgs>? ArtworkChanged;

    public ArtworkWindow(IReadOnlyList<GameEntry> games, ArtworkCache cache, ISteamGridDbClient client, string? gameId = null)
    {
        _cache = cache; _client = client; _connection = client as ArtworkConnection;
        InitializeComponent();
        GamePicker.ItemsSource = games.Select(game => new GameItem(game)).ToArray();
        _ready = true;
        Loaded += (_, _) => { GamePicker.SelectedIndex = games.Count == 0 ? -1 : Math.Max(0, Array.FindIndex(games.ToArray(), game => game.Id == gameId)); UpdateButtons(); };
        if (_connection is not null) _connection.Changed += Connection_Changed;
        Connection_Changed(this, EventArgs.Empty);
        Closed += (_, _) => { _closed = true; _operation?.Cancel(); if (_connection is not null) _connection.Changed -= Connection_Changed; };
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, string working)
    {
        if (_closed || _operation is not null) return;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        Status.Text = working;
        UpdateButtons();
        try { await action(operation.Token); }
        catch (OperationCanceledException) { if (!_closed) Status.Text = "Cancelled. Your saved artwork is retained."; }
        catch (ArtworkRequestException e) { if (!_closed) Status.Text = e.Message; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException or NotSupportedException)
        { if (!_closed) Status.Text = "The image or artwork cache could not be read or saved. Check the file format and storage permissions. Existing selections are retained."; }
        finally { _operation = null; if (!_closed) UpdateButtons(); }
    }

    private void UpdateButtons()
    {
        if (!_ready) return;
        var idle = _operation is null;
        var hasGame = Game is not null;
        foreach (var control in new Control[] { GamePicker, FacePicker, Matches, Candidates, OpenSettings }) control.IsEnabled = idle;
        SearchPanel.IsEnabled = idle && hasGame;
        LoadButton.IsEnabled = idle && hasGame && Matches.SelectedItem is ArtworkGame;
        ImportButton.IsEnabled = ResetButton.IsEnabled = idle && hasGame;
        FitImage.IsEnabled = idle;
        SaveFit.IsEnabled = idle && (Face == ArtworkFace.Cover ? _saved?.Cover : _saved?.Spine) is not null;
        UseButton.IsEnabled = idle && hasGame && _previewBytes is not null && _previewCandidate is not null;
        RefreshArtwork.IsEnabled = idle && hasGame && _saved?.Cover?.Selection.ImageUrl is not null;
        CancelWork.IsEnabled = !idle;
    }

    private async void Game_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Game is null) return;
        SearchTerm.Text = Game.Title;
        Matches.ItemsSource = null; Candidates.ItemsSource = null;
        await ShowSavedAsync();
    }
    private async void Face_Changed(object sender, SelectionChangedEventArgs e)
    { if (_ready && Game is not null) await ShowSavedAsync(); }

    private Task ShowSavedAsync() => RunAsync(async token =>
    {
        _previewBytes = null; _previewCandidate = null;
        _saved = await _cache.LoadAsync(Game!.Id, token);
        PreviewFace.Width = Face == ArtworkFace.Cover ? ShelfMetrics.CoverWidth : ShelfMetrics.SpineWidth;
        PreviewFace.Height = ShelfMetrics.CaseHeight;
        var saved = Face == ArtworkFace.Cover ? _saved.Cover : _saved.Spine;
        ArtworkPreview.Source = saved?.Image;
        SetSpinePreview(saved?.Selection.Origin == ArtworkOrigin.Derived);
        FitImage.IsChecked = saved?.Selection.Fit == ArtworkFit.Fit;
        ArtworkPreview.Stretch = Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill;
        Attribution.Text = saved is null ? "No saved image for this face" : Describe(saved.Selection);
        Status.Text = _saved.HasError ? "Some cached artwork could not be read. Unreadable data was preserved."
            : "Cached artwork loaded locally. Choose a local image or search for a cover. The shared connection is managed in Settings.";
    }, "Reading cached artwork…");

    private static string Describe(ArtworkSelection selection) => (selection.Origin == ArtworkOrigin.Derived ? "Derived spine · " : "") + (selection.Source == "SteamGridDB"
        ? $"SteamGridDB · grid #{selection.GridId}\nBy {selection.Author}\n{selection.ImageUrl}"
        : "Local image · saved for this game");

    private async void Search_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        Matches.ItemsSource = null; Candidates.ItemsSource = null;
        _previewBytes = null; _previewCandidate = null;
        Matches.ItemsSource = await _client.SearchAsync(SearchTerm.Text, token);
        Status.Text = Matches.Items.Count == 0 ? "No matches. Try another title." : "Select the matching game, then load its portrait covers.";
    }, "Searching SteamGridDB…");

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (Matches.SelectedItem is not ArtworkGame match) { Status.Text = "Select a matching game first."; return; }
        await RunAsync(async token =>
        {
            Candidates.ItemsSource = null; _previewBytes = null; _previewCandidate = null;
            Candidates.ItemsSource = (await _client.GetPortraitsAsync(match.Id, token)).Select(c => new CandidateItem(c)).ToArray();
            Status.Text = Candidates.Items.Count == 0 ? "No supported portrait covers. Choose a local image instead." : "Select a cover to preview it. Use selected cover saves it for this game.";
        }, "Loading portrait cover choices…");
    }

    private void Match_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        Candidates.ItemsSource = null;
        _previewBytes = null; _previewCandidate = null;
        UpdateButtons();
    }

    private async void SaveFit_Click(object sender, RoutedEventArgs e)
    {
        if (Game is null) return;
        await RunAsync(async token =>
        {
            await _cache.SetFitAsync(Game.Id, Face, Fit, token);
            _saved = await _cache.LoadAsync(Game.Id, CancellationToken.None);
            ArtworkChanged?.Invoke(this, new(Game.Id));
            Status.Text = "Image fit saved for this face.";
        }, "Saving image fit…");
    }

    private async void Candidate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Candidates.SelectedItem is not CandidateItem item) return;
        await RunAsync(async token =>
        {
            _previewBytes = null; _previewCandidate = null;
            var bytes = await _client.DownloadAsync(item.Candidate.ImageUrl, token);
            var image = await Task.Run(() => ArtworkImage.Decode(bytes), token);
            token.ThrowIfCancellationRequested();
            ArtworkPreview.Source = image;
            SetSpinePreview(Face == ArtworkFace.Spine);
            _previewBytes = bytes; _previewCandidate = item.Candidate;
            Attribution.Text = $"SteamGridDB · grid #{item.Candidate.Id}\nBy {item.Candidate.Author}\n{item.Candidate.ImageUrl}";
            Status.Text = "Preview ready. Use selected cover saves this choice; Close leaves it unchanged.";
        }, "Downloading selected cover preview…");
    }

    private async void Use_Click(object sender, RoutedEventArgs e)
    {
        if (Game is null || _previewBytes is null || _previewCandidate is null) return;
        await RunAsync(async token =>
        {
            // A provider cover chosen on the spine page becomes a derived spine; custom spines use local import.
            await _cache.SaveAsync(Game.Id, ArtworkFace.Cover, _previewBytes, Fit, _previewCandidate, token, (Matches.SelectedItem as ArtworkGame)?.Id);
            await _cache.DeriveSpineAsync(Game.Id, token);
            _saved = await _cache.LoadAsync(Game.Id, CancellationToken.None);
            ArtworkChanged?.Invoke(this, new(Game.Id));
            Status.Text = "Cover and derived spine saved. Independent custom spines are retained; both faces work offline.";
        }, "Saving cover…");
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (Game is null) return;
        var picker = new OpenFileDialog { Title = "Choose an image you have permission to use", Filter = "PNG or JPEG (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        await RunAsync(async token =>
        {
            var bytes = await Task.Run(() => ArtworkCache.ReadImageAsync(picker.FileName, token), token);
            await _cache.SaveAsync(Game.Id, Face, bytes, Fit, cancellationToken: token);
            _saved = await _cache.LoadAsync(Game.Id, CancellationToken.None);
            _previewBytes = null; _previewCandidate = null;
            var saved = Face == ArtworkFace.Cover ? _saved.Cover : _saved.Spine;
            ArtworkPreview.Source = saved?.Image;
            SetSpinePreview(saved?.Selection.Origin == ArtworkOrigin.Derived);
            Attribution.Text = "Local image · saved for this game";
            ArtworkChanged?.Invoke(this, new(Game.Id));
            Status.Text = "Local image saved. No network request was made.";
        }, "Validating and saving local image…");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var selection = _saved?.Cover?.Selection;
        if (Game is null || selection?.ImageUrl is null || selection.GridId is null) return;
        await RunAsync(async token =>
        {
            var url = new Uri(selection.ImageUrl);
            var bytes = await _client.DownloadAsync(url, token);
            await _cache.SaveAsync(Game.Id, ArtworkFace.Cover, bytes, selection.Fit,
                new(selection.GridId.Value, url, 600, 900, selection.Author ?? "Unknown"), token, selection.GameId);
            _saved = await _cache.LoadAsync(Game.Id, CancellationToken.None);
            _previewBytes = null; _previewCandidate = null;
            var refreshedFace = Face == ArtworkFace.Cover ? _saved.Cover : _saved.Spine;
            ArtworkPreview.Source = refreshedFace?.Image;
            SetSpinePreview(refreshedFace?.Selection.Origin == ArtworkOrigin.Derived);
            FitImage.IsChecked = selection.Fit == ArtworkFit.Fit;
            Attribution.Text = Describe(selection);
            ArtworkChanged?.Invoke(this, new(Game.Id));
            Status.Text = "Saved cover refreshed. Offline cache updated.";
        }, "Refreshing saved cover…");
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (Game is null) return;
        await RunAsync(async token =>
        {
            await _cache.ResetAsync(Game.Id, Face, token);
            _saved = await _cache.LoadAsync(Game.Id, CancellationToken.None);
            _previewBytes = null; _previewCandidate = null;
            ArtworkPreview.Source = null;
            SetSpinePreview(false);
            Attribution.Text = "No saved image for this face";
            ArtworkChanged?.Invoke(this, new(Game.Id));
            Status.Text = "This face was reset. Its placeholder or explicit sample image is shown on the shelf.";
        }, "Resetting artwork…");
    }

    private void Connection_Changed(object? sender, EventArgs e)
        => ConnectionStatus.Text = _connection?.Status ?? "Uses the shared artwork connection.";
    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
    private void SetSpinePreview(bool derived)
    {
        var show = Face == ArtworkFace.Spine && derived;
        SpineShade.Visibility = SpinePreviewTitle.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SpinePreviewTitle.Text = Game?.Title;
        UseButton.Content = Face == ArtworkFace.Spine ? "Use cover and derived spine" : "Use selected cover";
    }
    private void Fit_Changed(object sender, RoutedEventArgs e)
    { if (_ready) ArtworkPreview.Stretch = Fit == ArtworkFit.Fit ? Stretch.Uniform : Stretch.UniformToFill; }
    private void Cancel_Click(object sender, RoutedEventArgs e) => _operation?.Cancel();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
