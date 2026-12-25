using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using GameShelf.App.Audio;
using GameShelf.App.Controls;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>Every bundled sound, with the ones made for the event first. Selecting one plays it.</summary>
public partial class SoundPickerWindow : Window
{
    private const string AllPacks = "All packs", Suggested = "Suggested";
    private readonly Action<string> _play;
    private readonly ListCollectionView _view;
    private bool _filtering = true;

    public SoundPickerWindow(string eventName, SoundCue cue, string sound, Action<string> play)
    {
        _play = play;
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        Title = $"Choose a sound: {eventName}";
        var own = new SoundSet().Get(cue);
        var items = SoundCatalog.Packs.Select(pack => pack.Sounds.Get(cue)).Prepend(own).Distinct()
            .Select(id => new Item(Suggested, SoundCatalog.Find(id)!))
            .Concat(SoundCatalog.Sounds.Select(item => new Item(item.Category, item))).ToList();
        _view = new(items) { Filter = Matches };
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Item.Group)));
        PackFilter.ItemsSource = SoundCatalog.Packs.Select(pack => pack.Name).Prepend(AllPacks).ToArray();
        PackFilter.SelectedIndex = 0;
        Sounds.ItemsSource = _view;
        Sounds.SelectedItem = items.Find(item => item.Sound.Id == sound);
        _filtering = false;
        UpdateState();
        Loaded += (_, _) => { if (Sounds.SelectedItem is { } selected) Sounds.ScrollIntoView(selected); };
    }

    public static string? Show(Window? owner, string eventName, SoundCue cue, string sound, Action<string> play)
    {
        var dialog = new SoundPickerWindow(eventName, cue, sound, play);
        if (owner is not null) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true ? dialog.Selected : null;
    }

    internal string? Selected => (Sounds.SelectedItem as Item)?.Sound.Id;

    private bool Matches(object value)
    {
        var sound = ((Item)value).Sound;
        return (PackFilter.SelectedItem is not string pack || pack == AllPacks || pack == sound.PackName)
            && Search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
                $"{sound.Name} {sound.PackName} {sound.Category} {sound.Description}".Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_filtering) return;
        _filtering = true; // A selection moved or cleared by filtering is not a choice to play.
        try { _view.Refresh(); }
        finally { _filtering = false; }
        UpdateState();
    }

    private void UpdateState()
    {
        Use.IsEnabled = Selected is not null;
        Empty.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Sounds_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filtering) return;
        UpdateState();
        if (Selected is { } sound) _play(sound);
    }

    // Clicking the selected sound again changes no selection, but should still be heard.
    private void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { IsSelected: true } && e.ClickCount == 1 && Selected is { } sound) _play(sound);
    }

    private void Item_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && Selected is not null) DialogResult = true;
    }

    private void Use_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    internal sealed record Item(string Group, SoundInfo Sound)
    {
        public string AccessibleName => $"{Sound.Name}, {Sound.PackName}. {Sound.Description}";
        public override string ToString() => Sound.Name;
    }
}
