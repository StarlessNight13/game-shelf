using System.IO;
using GameShelf.App.Background;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Coordinates explicit preference saves with the separately owned Windows startup entry.</summary>
public sealed class SettingsSession(JsonSettingsStore store, ILogonStartup startup)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public SettingsLoadResult Loaded { get; private set; } = new(new(), false);
    public UserSettings Current => Loaded.Settings;
    public ILogonStartup Startup => startup;
    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try { Loaded = await store.LoadAsync(); }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(UserSettings settings, bool updateStartup = true)
    {
        await _gate.WaitAsync();
        try
        {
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
        }
        finally { _gate.Release(); }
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
