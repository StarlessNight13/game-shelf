using System.Windows;
using System.Diagnostics;
using System.IO;
using GameShelf.App.Controls;
using GameShelf.App.Updates;

namespace GameShelf.App.Settings;

public partial class SettingsWindow
{
    private UpdateService? _updates;
    private CancellationTokenSource? _updateWork;
    private UpdateRelease? _availableUpdate;
    private StagedUpdate? _stagedUpdate;
    private InstallTarget? _installTarget;
    private bool _updatesClosed;

    private void InitializeUpdates(string? dataDirectory)
    {
        var version = typeof(App).Assembly.GetName().Version;
        UpdateVersion.Text = $"Current version: {version?.ToString(3) ?? "unknown"}";
        if (dataDirectory is null)
        {
            CheckUpdates.IsEnabled = false;
            UpdateStatus.Text = "Updates are unavailable in this diagnostic editor. View releases on GitHub instead.";
            return;
        }
        var defaultData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf");
        var normalProfile = string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(defaultData)), StringComparison.OrdinalIgnoreCase);
        _installTarget = normalProfile ? InstallTarget.TryDetect() : null;
        if (_installTarget is null)
            UpdateStatus.Text = "In-app installation requires the standard installed version and normal data folder. Other installations can download a release from GitHub.";
        _updates = new UpdateService(stagingDirectory: Path.Combine(dataDirectory, "Updates"));
    }

    internal void SetUpdateServiceForTesting(UpdateService service)
    {
        if (_updateWork is not null || _updatesClosed) throw new InvalidOperationException();
        _updates?.Dispose();
        _updates = service;
        CheckUpdates.IsEnabled = true;
    }

    private void ViewReleases_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/StarlessNight13/game-shelf/releases") { UseShellExecute = true }); }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { UpdateStatus.Text = "Could not open releases in your browser. Visit github.com/StarlessNight13/game-shelf/releases."; }
    }

    private void CloseUpdates()
    {
        _updatesClosed = true;
        _updateWork?.Cancel();
        DiscardStagedUpdate();
        // The in-flight operation disposes the service after it observes cancellation.
        if (_updateWork is null) _updates?.Dispose();
    }

    private void DiscardStagedUpdate()
    {
        if (_stagedUpdate is not null) _updates?.Discard(_stagedUpdate);
        _stagedUpdate = null;
    }

    private void SetUpdateBusy(bool busy)
    {
        CheckUpdates.IsEnabled = !busy;
        DownloadUpdate.IsEnabled = !busy && _availableUpdate is not null && _installTarget is not null;
        InstallUpdate.IsEnabled = !busy && _stagedUpdate is not null && _installTarget is not null;
        CancelUpdate.IsEnabled = busy;
        // Show the next step only; the current one stays in place, disabled, while it runs.
        var install = _stagedUpdate is not null && _installTarget is not null;
        var download = !install && _availableUpdate is not null && _installTarget is not null;
        InstallUpdate.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
        DownloadUpdate.Visibility = download ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdates.Visibility = install || download ? Visibility.Collapsed : Visibility.Visible;
        CancelUpdate.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!busy) UpdateProgress.Visibility = Visibility.Collapsed;
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_updateWork is not null || _updates is null) return;
        using var work = new CancellationTokenSource();
        _updateWork = work;
        _availableUpdate = null; DiscardStagedUpdate();
        SetUpdateBusy(true); UpdateProgress.Visibility = Visibility.Collapsed;
        UpdateStatus.Text = "Checking GitHub for a stable release…";
        try
        {
            var release = await _updates.CheckAsync(work.Token);
            if (_updatesClosed) return;
            _availableUpdate = release;
            UpdateStatus.Text = release is null ? "Game Shelf is up to date." :
                _installTarget is null ? $"Version {release.Version} is available on GitHub. This installation or data folder must be updated manually." :
                $"Version {release.Version} is available. Download it when ready.";
        }
        catch (OperationCanceledException) { if (!_updatesClosed) UpdateStatus.Text = "Update check cancelled."; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { if (!_updatesClosed) UpdateStatus.Text = "Could not check for updates. Check your connection and try again. " + exception.Message; }
        finally { FinishUpdateWork(); }
    }

    private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateWork is not null || _updates is null || _availableUpdate is null || _installTarget is null) return;
        using var work = new CancellationTokenSource();
        _updateWork = work; DiscardStagedUpdate();
        SetUpdateBusy(true); UpdateProgress.Value = 0; UpdateProgress.Visibility = Visibility.Visible;
        UpdateStatus.Text = "Downloading and verifying the update…";
        var progress = new Progress<double>(value =>
        {
            if (!_updatesClosed && ReferenceEquals(_updateWork, work)) UpdateProgress.Value = Math.Clamp(value * 100, 0, 100);
        });
        try
        {
            var staged = await _updates.DownloadAsync(_availableUpdate, progress, work.Token);
            if (_updatesClosed) { _updates.Discard(staged); return; }
            _stagedUpdate = staged;
            UpdateProgress.Value = 100;
            UpdateStatus.Text = staged.SupportsSilentUpdate
                ? "Download verified. Update and restart will install quietly and reopen Game Shelf. The update package is unsigned."
                : "Download verified. This release cannot update quietly, so its installer will open for you to finish. The update package is unsigned.";
            InstallUpdate.Content = staged.SupportsSilentUpdate ? "Update and restart" : "Open installer";
        }
        catch (OperationCanceledException) { if (!_updatesClosed) UpdateStatus.Text = "Download cancelled."; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { if (!_updatesClosed) UpdateStatus.Text = "Could not download or verify the update. Check your connection and try again. " + exception.Message; }
        finally { FinishUpdateWork(); }
    }

    private void FinishUpdateWork()
    {
        _updateWork = null;
        if (_updatesClosed) _updates?.Dispose();
        else SetUpdateBusy(false);
    }

    private void CancelUpdate_Click(object sender, RoutedEventArgs e) => _updateWork?.Cancel();

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _rollingBack || _updateWork is not null || _stagedUpdate is null || _installTarget is null) return;
        if (Owner is not MainWindow { CanExitForUpdate: true })
        { UpdateStatus.Text = "Game Shelf is busy saving. Wait for it to finish before installing."; return; }
        var (action, button) = _stagedUpdate switch
        {
            { SupportsSilentUpdate: true } => ("Game Shelf will close briefly, install the update quietly, and reopen.", "Update and restart"),
            { SupportsAutomaticRestart: true } => ("Game Shelf will close and the installer will open. Game Shelf reopens after Setup finishes.", "Open installer"),
            _ => ("Game Shelf will close and the installer will open. Start Game Shelf again after Setup finishes.", "Open installer")
        };
        if (!FluentDialog.Show(this, action + " Unsaved settings edits and previews will be discarded. Save your settings first if you want to keep them. Continue?",
                "Update Game Shelf", button, cancellable: true)) return;
        if (_saving || _rollingBack || _updatesClosed || _updateWork is not null || _stagedUpdate is null || _installTarget is null) return;
        CheckUpdates.IsEnabled = DownloadUpdate.IsEnabled = InstallUpdate.IsEnabled = false;
        if (!await RollbackAsync(ending: false) || _updatesClosed)
        { if (!_updatesClosed) SetUpdateBusy(false); return; }
        if (Owner is not MainWindow { CanExitForUpdate: true })
        { UpdateStatus.Text = "Game Shelf is busy saving. Wait for it to finish before installing."; SetUpdateBusy(false); return; }
        try
        {
            if (!InstallerHandoff.Start(_stagedUpdate, _installTarget))
            { UpdateStatus.Text = "The installer could not be started. Your settings preview was restored; try again."; SetUpdateBusy(false); return; }
            // The installer now owns the staged file; do not delete it during window closure.
            _stagedUpdate = null;
            _session.EndPreview(); _committed = true;
            try { _previewEnded?.Invoke(); } catch (Exception exception) when (exception is not OutOfMemoryException) { }
            var owner = Owner;
            Close();
            owner?.Close();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { UpdateStatus.Text = "The installer could not be started. Your settings preview was restored. " + exception.Message; SetUpdateBusy(false); }
    }
}
