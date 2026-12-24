using System.IO;
using System.Windows;
using GameShelf.App.Background;
using GameShelf.App.Settings;
using GameShelf.Core.Settings;
using GameShelf.App.Controls;

namespace GameShelf.App;

public partial class App : Application
{
    public string? SampleArtworkDirectory { get; private set; }
    public string ArtworkCacheDirectory { get; private set; } = Artwork.ArtworkCache.DefaultRoot;
    /// <summary>Development only: show invented play sessions instead of the saved history.</summary>
    public bool SamplePlaytime { get; private set; }
    public bool StartOnDesktop { get; private set; }
    public int MonitorIndex { get; private set; }
    public bool StartWithInstalledGames { get; private set; }
    public bool LogonLaunch { get; private set; }
    public string DataDirectory { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf");
    public SettingsSession? Settings { get; private set; }
    internal SingleInstance? Instance { get; private set; }
    public List<string> SteamRoots { get; } = [];
    public List<string> EpicManifestDirectories { get; } = [];

    protected override async void OnStartup(StartupEventArgs e)
    {
        bool desktopSpecified = false, installedSpecified = false, monitorSpecified = false, cacheSpecified = false;
        try
        {
            for (var i = 0; i < e.Args.Length; i++)
            {
                switch (e.Args[i])
                {
                    case "--desktop": StartOnDesktop = true; desktopSpecified = true; break;
                    case "--preview": StartOnDesktop = false; desktopSpecified = true; break;
                    case "--installed": StartWithInstalledGames = true; installedSpecified = true; break;
                    case "--demo": StartWithInstalledGames = false; installedSpecified = true; break;
                    case "--logon": LogonLaunch = true; break;
                    case "--data-directory" when i + 1 < e.Args.Length:
                        DataDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(e.Args[++i])); break;
                    case "--steam-root" when i + 1 < e.Args.Length:
                        SteamRoots.Add(Path.GetFullPath(e.Args[++i])); break;
                    case "--epic-manifests" when i + 1 < e.Args.Length:
                        EpicManifestDirectories.Add(Path.GetFullPath(e.Args[++i])); break;
                    case "--sample-artwork" when i + 1 < e.Args.Length:
                        SampleArtworkDirectory = Path.GetFullPath(e.Args[++i]); break;
                    case "--sample-playtime": SamplePlaytime = true; break;
                    case "--artwork-cache" when i + 1 < e.Args.Length:
                        ArtworkCacheDirectory = Path.GetFullPath(e.Args[++i]); cacheSpecified = true; break;
                    case "--monitor" when i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var index) && index >= 0:
                        MonitorIndex = index; monitorSpecified = true; i++; break;
                    default: throw new ArgumentException("Unknown or incomplete option.");
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            FluentDialog.Show(null, "Usage: GameShelf.App [--installed|--demo] [--steam-root <folder>] [--epic-manifests <folder>] [--desktop|--preview] [--monitor <index>] [--sample-artwork <folder>] [--sample-playtime] [--artwork-cache <folder>] [--data-directory <folder>]", "Game Shelf");
            Shutdown(1);
            return;
        }

        try
        {
            Instance = new SingleInstance(DataDirectory);
            if (!Instance.IsPrimary) { Shutdown(); return; }
            if (!cacheSpecified) ArtworkCacheDirectory = Path.Combine(DataDirectory, "artwork");
            var defaultData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf");
            ILogonStartup startup = string.Equals(DataDirectory, defaultData, StringComparison.OrdinalIgnoreCase)
                ? new WindowsLogonStartup(Environment.ProcessPath) : new IsolatedLogonStartup();
            Settings = new(new JsonSettingsStore(Path.Combine(DataDirectory, "settings.json")), startup);
            await Task.Run(Settings.LoadAsync);
            if (!desktopSpecified) StartOnDesktop = Settings.Current.DesktopMode;
            if (!installedSpecified) StartWithInstalledGames = Settings.Current.InstalledLibrary;
            MonitorWasSpecified = monitorSpecified;
            base.OnStartup(e);
            var window = new MainWindow();
            MainWindow = window;
            if (StartOnDesktop) await window.InitializeAsync();
            else window.Show();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            FluentDialog.Show(null, "Game Shelf could not initialize its user settings or instance guard. Check access to the application data folder.", "Game Shelf");
            Shutdown(1);
        }
    }

    internal bool MonitorWasSpecified { get; private set; }
    protected override void OnExit(ExitEventArgs e) { Instance?.Dispose(); base.OnExit(e); }
}
