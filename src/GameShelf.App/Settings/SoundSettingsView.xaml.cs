using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using GameShelf.App.Audio;
using GameShelf.App.Controls;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>
/// The Sounds page. The chosen sounds, volume and switches belong to the settings draft; saved packs are
/// stored at once. Changing a sound never touches the pack it came from.
/// </summary>
public partial class SoundSettingsView : UserControl
{
    private static readonly UserSettings Defaults = new();
    private readonly SoundEventRow[] _rows =
    [
        new(SoundCue.Hover, "Hover", "A game is highlighted.", first: true),
        new(SoundCue.Launch, "Launch", "A game is launched."),
        new(SoundCue.Error, "Launch failed", "A game could not be launched."),
        new(SoundCue.MenuOpen, "Menu opens", "Right-click menus."),
        new(SoundCue.MenuClose, "Menu closes", "Silent when a choice plays its own sound."),
        new(SoundCue.DetailsOpen, "Game details open", "The details light turns on."),
        new(SoundCue.DetailsClose, "Game details close", "The details light turns off."),
        new(SoundCue.DockShow, "Dock appears", "Smart Auto-Hide brings the Dock back."),
        new(SoundCue.DockHide, "Dock hides", "Smart Auto-Hide hides the Dock.")
    ];
    private SoundPackLibrary? _library;
    private Action<string, double>? _preview;
    private IReadOnlyList<SoundPackInfo> _saved = [];
    private string _pack = SoundSet.DefaultPack;
    private SoundSet _sounds = new();
    private bool _updating;

    public SoundSettingsView()
    {
        InitializeComponent();
        Events.ItemsSource = _rows;
        Confirm = (message, title, confirm) => FluentDialog.Show(Window.GetWindow(this), message, title, confirm, cancellable: true);
        AskName = (title, name, check) => NameDialog.Show(Window.GetWindow(this), title, name, check);
        PickSound = (title, cue, sound) => SoundPickerWindow.Show(Window.GetWindow(this), title, cue, sound, Play);
        Refresh();
    }

    public event EventHandler? Changed;
    public event EventHandler? ResetRequested;
    public event EventHandler<string>? StatusChanged;

    // Background checks replace these, because they must not open windows.
    internal Func<string, string, string, bool> Confirm { get; set; }
    internal Func<string, string, Func<string, string?>, string?> AskName { get; set; }
    internal Func<string, SoundCue, string, string?> PickSound { get; set; }
    internal IReadOnlyList<SoundEventRow> Rows => _rows;

    private SoundPackInfo? Base => SoundCatalog.Packs.Concat(_saved).FirstOrDefault(pack => pack.Id == _pack);
    private bool IsCustom => Base?.Sounds != _sounds;
    private bool IsSaved => _saved.Any(pack => pack.Id == _pack);

    /// <param name="library">Null leaves saving packs unavailable.</param>
    /// <param name="preview">Plays a sound at a volume in percent.</param>
    internal void Attach(SoundPackLibrary? library, Action<string, double>? preview) => (_library, _preview) = (library, preview);

    public void Populate(UserSettings settings)
    {
        (_pack, _sounds) = (settings.SoundPack, settings.Sounds);
        Volume.Value = settings.SoundEffectsVolumePercent;
        foreach (var row in _rows) row.IsOn = settings.IsSoundEnabled(row.Cue);
        CodecNote.Visibility = Mp3Decoder.IsAvailable ? Visibility.Collapsed : Visibility.Visible;
        ReloadPacks();
    }

    public void ResetToDefaults() => Populate(Defaults);

    public UserSettings ApplyTo(UserSettings settings)
    {
        bool IsOn(SoundCue cue) => _rows.First(row => row.Cue == cue).IsOn;
        return settings with
        {
            SoundEffectsVolumePercent = Volume.Value, SoundPack = _pack, Sounds = _sounds,
            HoverSoundEnabled = IsOn(SoundCue.Hover), LaunchSoundEnabled = IsOn(SoundCue.Launch), ErrorSoundEnabled = IsOn(SoundCue.Error),
            MenuOpenSoundEnabled = IsOn(SoundCue.MenuOpen), MenuCloseSoundEnabled = IsOn(SoundCue.MenuClose),
            DetailsOpenSoundEnabled = IsOn(SoundCue.DetailsOpen), DetailsCloseSoundEnabled = IsOn(SoundCue.DetailsClose),
            DockShowSoundEnabled = IsOn(SoundCue.DockShow), DockHideSoundEnabled = IsOn(SoundCue.DockHide)
        };
    }

    private void ReloadPacks()
    {
        try { _saved = _library?.List() ?? []; }
        catch (Exception exception) when (SoundPackLibrary.IsStorageError(exception))
        { _saved = []; StatusChanged?.Invoke(this, "Your saved sound packs could not be read."); }
        Refresh();
    }

    /// <summary>Shows the current choice. Selecting here is not a choice by the user.</summary>
    private void Refresh()
    {
        _updating = true;
        try
        {
            var choices = SoundCatalog.Packs.Concat(_saved).Select(pack => new PackChoice(pack, pack.Name)).ToList();
            var current = choices.Find(choice => choice.Pack!.Id == _pack);
            if (IsCustom)
            {
                current = new(null, Base is { } origin ? $"Custom (based on {origin.Name})" : "Custom");
                choices.Insert(0, current);
            }
            Packs.ItemsSource = choices;
            Packs.SelectedItem = current;
            PackRow.Description = IsCustom ? "Your changes. The original pack stays as it was." : Base!.Description;

            var canSave = _library is not null;
            SavePack.Visibility = Show(canSave && IsCustom);
            UpdatePack.Visibility = Show(canSave && IsCustom && IsSaved);
            UpdatePack.Content = new TextBlock { Text = $"Update “{Base?.Name}”", TextTrimming = TextTrimming.CharacterEllipsis };
            RenamePack.Visibility = DeletePack.Visibility = Show(canSave && !IsCustom && IsSaved);
            PackActions.Visibility = Show(canSave && (IsCustom || IsSaved));
            foreach (var row in _rows)
            {
                var sound = SoundCatalog.Resolve(_sounds, row.Cue);
                row.SoundName = $"{sound.PackName} · {sound.Name}";
            }
        }
        finally { _updating = false; }

        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Choose(string pack, SoundSet sounds)
    {
        (_pack, _sounds) = (pack, sounds);
        Refresh();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Play(string sound) => _preview?.Invoke(sound, Volume.Value);

    private void Packs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || Packs.SelectedItem is not PackChoice { Pack: { } pack }) return;
        if (IsCustom && !Confirm("Your changed sounds are not saved as a pack. Switching packs discards them.", "Discard custom sounds?", "Discard"))
        {
            Refresh();
            return;
        }
        Choose(pack.Id, pack.Sounds);
        Play(SoundCatalog.Resolve(pack.Sounds, SoundCue.Launch).Id);
    }

    private void PlaySound_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SoundEventRow row }) Play(SoundCatalog.Resolve(_sounds, row.Cue).Id);
    }

    private void ChooseSound_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SoundEventRow row }) ChooseSound(row);
    }

    internal void ChooseSound(SoundEventRow row)
    {
        var current = SoundCatalog.Resolve(_sounds, row.Cue).Id;
        if (PickSound(row.Name, row.Cue, current) is { } picked && picked != current) Choose(_pack, _sounds.With(row.Cue, picked));
    }

    private void SavePack_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || AskName("Save as new pack", "", name => CheckName(name)) is not { } name) return;
        Store(() =>
        {
            _pack = _library.Save(name, _sounds).Id;
            return $"Saved the pack “{name}”. Save settings to keep using it.";
        });
    }

    private void UpdatePack_Click(object sender, RoutedEventArgs e) => Store(() =>
        $"Updated the pack “{_library!.Update(_pack, _sounds).Name}”. Save settings to keep using it.");

    private void RenamePack_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || AskName("Rename pack", Base!.Name, name => CheckName(name, _pack)) is not { } name) return;
        Store(() => $"Renamed the pack to “{_library.Rename(_pack, name).Name}”.");
    }

    private void DeletePack_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || !Confirm($"Delete “{Base!.Name}”? Its sounds stay in use until you choose another pack.", "Delete sound pack", "Delete")) return;
        Store(() =>
        {
            _library.Delete(_pack);
            return "The pack was deleted. Its sounds stay in use as custom sounds.";
        });
    }

    private string? CheckName(string name, string? except = null)
    {
        try { return _library!.CheckName(name, except); }
        catch (Exception exception) when (SoundPackLibrary.IsStorageError(exception)) { return "Your saved sound packs could not be read."; }
    }

    private void Store(Func<string> change)
    {
        string message;
        try { message = change(); }
        catch (Exception exception) when (SoundPackLibrary.IsStorageError(exception))
        { message = "The sound pack could not be changed. Check access to the Game Shelf data folder."; }
        ReloadPacks();
        Changed?.Invoke(this, EventArgs.Empty);
        StatusChanged?.Invoke(this, message);
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke(this, EventArgs.Empty);

    private void ResetVolume_Click(object sender, RoutedEventArgs e)
    {
        var focused = ResetVolume.IsKeyboardFocused;
        Volume.Value = Defaults.SoundEffectsVolumePercent;
        if (focused) Volume.Focus();
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ResetVolume is not null) ResetVolume.Visibility = Volume.Value == Defaults.SoundEffectsVolumePercent ? Visibility.Hidden : Visibility.Visible;
    }

    /// <param name="Pack">Null for the unsaved custom sounds.</param>
    internal sealed record PackChoice(SoundPackInfo? Pack, string Label)
    { public override string ToString() => Label; }
}

/// <summary>One event on the Sounds page.</summary>
internal sealed class SoundEventRow(SoundCue cue, string name, string description, bool first = false) : INotifyPropertyChanged
{
    private bool _isOn;
    private string _soundName = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public SoundCue Cue => cue;
    public string Name => name;
    public string Description => description;
    public bool ShowDivider => !first;
    public string PlayName => $"Play {name} sound";
    public string ChooseName => $"{name} sound: {SoundName}";
    public string ToggleName => $"{name} sound";

    public bool IsOn
    {
        get => _isOn;
        set { _isOn = value; Raise(nameof(IsOn)); }
    }

    public string SoundName
    {
        get => _soundName;
        set { _soundName = value; Raise(nameof(SoundName)); Raise(nameof(ChooseName)); }
    }

    private void Raise(string property) => PropertyChanged?.Invoke(this, new(property));
}
