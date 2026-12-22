using System.Text.Json;

namespace GameShelf.Core.Settings;

public sealed record SettingsLoadResult(UserSettings Settings, bool CanSave, string? Warning = null);

/// <summary>
/// One current-user writer; invalid/future data stays read-only until explicit reset.
/// File work (including the durable flush) runs on the thread pool, never on the caller's context.
/// </summary>
public sealed class JsonSettingsStore(string path)
{
    public const int MaximumBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _canSave;
    public string FilePath { get; } = Path.GetFullPath(path);
    public string BackupPath => FilePath + ".bak";

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => LoadFilesAsync(token), CancellationToken.None).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private async Task<SettingsLoadResult> LoadFilesAsync(CancellationToken token)
    {
        if (!File.Exists(FilePath) && !File.Exists(BackupPath))
        { _canSave = true; return new(new(), true); }
        try
        {
            var settings = await ReadAsync(FilePath, token);
            if (File.Exists(BackupPath))
            {
                try { await ReadAsync(BackupPath, token); }
                catch (Exception backupError) when (IsStorageError(backupError))
                {
                    _canSave = false;
                    return new(settings, false, "The settings backup is invalid, unavailable or from a newer version. Current preferences are in use; reset settings to enable edits and preserve both files.");
                }
            }
            _canSave = true;
            return new(settings, true);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            _canSave = false;
            try
            {
                var backup = await ReadAsync(BackupPath, token);
                return new(backup, false, "Settings could not be read. A validated backup is in use; reset settings to enable edits. The original file is preserved.");
            }
            catch (Exception backupError) when (IsStorageError(backupError))
            { return new(new(), false, "Settings are invalid, unavailable or from a newer version. Defaults are in use; reset settings to enable edits. Existing files are preserved."); }
        }
    }

    public async Task SaveAsync(UserSettings settings, CancellationToken token = default)
    {
        settings.Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Settings are too large.");
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { await Task.Run(() => ReplaceFilesAsync(bytes, token), CancellationToken.None).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private async Task ReplaceFilesAsync(byte[] bytes, CancellationToken token)
    {
        if (!_canSave) throw new InvalidDataException("Reset settings before editing preserved data.");
        // Check the disk again before replacing it, including externally changed/future data.
        if (File.Exists(FilePath)) await ReadAsync(FilePath, token);
        if (File.Exists(BackupPath)) await ReadAsync(BackupPath, token);
        await WriteAsync(bytes, token);
    }

    public async Task ResetAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { await Task.Run(() => ResetFilesAsync(token), CancellationToken.None).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private async Task ResetFilesAsync(CancellationToken token)
    {
        // Explicit reset archives both files rather than discarding unreadable data.
        var suffix = ".preserved-" + Guid.NewGuid().ToString("N");
        foreach (var file in new[] { FilePath, BackupPath })
            if (File.Exists(file)) File.Move(file, file + suffix);
        _canSave = false;
        await WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new UserSettings(), Json), token);
        _canSave = true;
    }

    private async Task WriteAsync(byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, token);
                await stream.FlushAsync(token);
                stream.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, BackupPath);
            else File.Move(temporary, FilePath);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static async Task<UserSettings> ReadAsync(string file, CancellationToken token)
    {
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("Settings are too large.");
        // Bound the actual read as well as the observed file size.
        var bytes = new byte[MaximumBytes + 1];
        var length = 0;
        while (length < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(length), token);
            if (read == 0) break;
            length += read;
        }
        if (length > MaximumBytes) throw new InvalidDataException("Settings are too large.");
        using var document = JsonDocument.Parse(bytes.AsMemory(0, length));
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema) || schema is < 0 or > 1)
            throw new InvalidDataException("Unsupported settings version.");
        var root = document.RootElement;
        var hadBoardWidgets = root.TryGetProperty("boardWidgets", out var boardWidgetsElement);
        var settings = JsonSerializer.Deserialize<UserSettings>(bytes.AsSpan(0, length), Json)
            ?? throw new InvalidDataException("Settings are empty.");
        if (!hadBoardWidgets)
        {
            // Older board appearance remains available as the LibraryLabel widget. Fresh stores
            // receive the new centered GameCount default from BoardWidgetSettings.
            var appearance = new BoardAppearance
            {
                Material = BoardMaterial.Classic, BorderColor = "#B0121418", CornerRadius = settings.BoardRadiusTopLeft,
                Text = settings.BoardText, MenuBackground = "#B0121418", MenuTextColor = settings.BoardTextColor,
                FontSize = settings.DropdownFontSize, FontWeight = BoardFontWeight.Bold
            };
            settings = settings with { BoardWidgets = new BoardWidgetSettings { Appearance = appearance,
                Widgets = Enum.GetValues<BoardWidgetKind>().Select(kind => new BoardWidget(kind, kind == BoardWidgetKind.LibraryLabel,
                    kind == BoardWidgetKind.LibraryLabel ? BoardWidgetZone.Center : BoardWidgetZone.Right, (int)kind)).ToArray() } };
        }
        else if (boardWidgetsElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid board widget settings.");
        // Legacy dockFrostedGlass maps to a dock background only when the new property is absent;
        // an explicit dockBackground always takes precedence.
        if (!root.TryGetProperty("dockBackground", out _)
            && root.TryGetProperty("dockFrostedGlass", out var dockFrostedGlass))
        {
            var migratedBackground = dockFrostedGlass.ValueKind switch
            {
                JsonValueKind.True => DockBackgroundKind.Mica,
                JsonValueKind.False => DockBackgroundKind.Solid,
                _ => throw new InvalidDataException("Invalid dock background settings.")
            };
            settings = settings with { DockBackground = migratedBackground };
        }
        // Version 0 is the same preference shape; version 1 formalizes bounds and backup behavior.
        // Retired layout values (1 = Action Bubble, 3 = Carousel) and removed Dock launch/visibility
        // animations fall back safely without losing other preferences.
        var launchAnimation = UserSettings.IsRetiredDockLaunchAnimation((int)settings.DockLaunchAnimation)
            ? DockLaunchAnimationKind.SpringBounce
            : settings.DockLaunchAnimation;
        var appearanceAnimation = UserSettings.IsRetiredDockVisibilityAnimation((int)settings.DockAppearanceAnimation)
            ? DockVisibilityAnimationKind.Unfold
            : settings.DockAppearanceAnimation;
        var disappearanceAnimation = settings.DockDisappearanceAnimation is { } retiredDisappearance
            && UserSettings.IsRetiredDockVisibilityAnimation((int)retiredDisappearance)
            ? (DockVisibilityAnimationKind?)null
            : settings.DockDisappearanceAnimation;
        settings = settings with
        {
            Version = 1,
            Layout = (int)settings.Layout is 1 or 3 ? LayoutMode.Shelf : settings.Layout,
            DockLaunchAnimation = launchAnimation,
            DockAppearanceAnimation = appearanceAnimation,
            DockDisappearanceAnimation = disappearanceAnimation
        };
        settings.Validate();
        return settings;
    }

    public static bool IsStorageError(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException;
}
