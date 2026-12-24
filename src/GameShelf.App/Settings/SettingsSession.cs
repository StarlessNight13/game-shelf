using System.IO;
using GameShelf.App.Background;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Coordinates explicit preference saves with the separately owned Windows startup entry.</summary>
public sealed class SettingsSession(JsonSettingsStore store, ILogonStartup startup)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UserSettings? _previewOriginal;
    public bool IsPreviewing => _previewOriginal is not null;
    public SettingsLoadResult Loaded { get; private set; } = new(new(), false);
    public UserSettings Current => Loaded.Settings;
    /// <summary>The preferences on disk, without an unsaved dialog preview.</summary>
    public UserSettings Saved => _previewOriginal ?? Current;
    public ILogonStartup Startup => startup;
    public void BeginPreview()
    {
        _gate.Wait();
        try { BeginPreviewCore(); }
        finally { _gate.Release(); }
    }

    public async Task BeginPreviewAsync()
    {
        await _gate.WaitAsync();
        try { BeginPreviewCore(); }
        finally { _gate.Release(); }
    }

    private void BeginPreviewCore()
    {
        if (_previewOriginal is not null) throw new InvalidOperationException("A settings preview is already active.");
        _previewOriginal = Current;
    }

    public void Preview(UserSettings settings)
    {
        settings.Validate();
        if (_previewOriginal is null) throw new InvalidOperationException("No settings preview is active.");
        Loaded = Loaded with { Settings = settings };
    }

    public UserSettings RollbackPreview(bool keepPreview = false)
    {
        if (_previewOriginal is not { } original) return Current;
        Loaded = Loaded with { Settings = original };
        if (!keepPreview) _previewOriginal = null;
        return original;
    }

    public void EndPreview() => _previewOriginal = null;
    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try { Loaded = await store.LoadAsync(); }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(UserSettings settings, bool updateStartup = true)
    {
        await SaveCoreAsync(settings, updateStartup, previewSave: false);
    }

    public async Task SavePreviewAsync(UserSettings settings, bool updateStartup = true)
    {
        await SaveCoreAsync(settings, updateStartup, previewSave: true);
    }

    /// <summary>Applies an update to the latest saved settings while holding the save gate.</summary>
    public async Task UpdateAsync(Func<UserSettings, UserSettings> update, bool updateStartup = true)
    {
        ArgumentNullException.ThrowIfNull(update);
        await _gate.WaitAsync();
        try
        {
            if (IsPreviewing)
                throw new InvalidOperationException("Save the settings dialog draft through its explicit Save action.");
            var settings = update(Current);
            await SaveCoreUnderGateAsync(settings, updateStartup, previewSave: false);
        }
        finally { _gate.Release(); }
    }

    public async Task RecordLaunchAsync(string gameId)
    {
        await _gate.WaitAsync();
        try
        {
            if (!Loaded.CanSave) return;
            var counts = new Dictionary<string, long>(Current.GameLaunchCounts, StringComparer.Ordinal);
            if (!counts.ContainsKey(gameId) && counts.Count >= 10000) return;
            counts[gameId] = counts.GetValueOrDefault(gameId) is var count && count < long.MaxValue ? count + 1 : long.MaxValue;
            // Usage survives Cancel, without persisting an unsaved preference preview.
            var saved = (_previewOriginal ?? Current) with { GameLaunchCounts = counts };
            await store.SaveAsync(saved);
            Loaded = Loaded with { Settings = Current with { GameLaunchCounts = counts } };
            if (_previewOriginal is not null) _previewOriginal = saved;
        }
        finally { _gate.Release(); }
    }

    private async Task SaveCoreAsync(UserSettings settings, bool updateStartup, bool previewSave)
    {
        await _gate.WaitAsync();
        try
        {
            if (previewSave != IsPreviewing)
                throw new InvalidOperationException(previewSave
                    ? "No settings preview is active."
                    : "Save the settings dialog draft through its explicit Save action.");
            await SaveCoreUnderGateAsync(settings, updateStartup, previewSave);
        }
        finally { _gate.Release(); }
    }

    private async Task SaveCoreUnderGateAsync(UserSettings settings, bool updateStartup, bool previewSave)
    {
        settings = settings with { GameLaunchCounts = Current.GameLaunchCounts };
        settings.Validate();
        if (!Loaded.CanSave) throw new InvalidDataException("Reset the preserved settings before saving.");
        var previous = updateStartup && startup.IsEnabled;
        var changed = updateStartup && previous != settings.LaunchAtLogon;
        if (changed) startup.SetEnabled(settings.LaunchAtLogon);
        try { await store.SaveAsync(settings); }
        catch
        {
            if (changed)
            {
                try { startup.SetEnabled(previous); }
                catch (Exception rollback) when (rollback is not OutOfMemoryException)
                { throw new InvalidOperationException("Settings could not be saved and startup could not be restored. Check the Game Shelf entry in Windows Startup apps."); }
            }
            throw;
        }
        Loaded = new(settings, true);
        if (previewSave) _previewOriginal = null;
    }

    public async Task ResetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await store.ResetAsync();
            Loaded = await store.LoadAsync();
            // Reset does not install/remove a Run entry. The actual registry state is shown in the UI.
        }
        finally { _gate.Release(); }
    }
}
