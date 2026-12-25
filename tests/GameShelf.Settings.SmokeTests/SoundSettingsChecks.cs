using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameShelf.App.Audio;
using GameShelf.App.Background;
using GameShelf.App.Settings;
using GameShelf.Core.Settings;

/// <summary>The Sounds page and saved packs. No window opens and nothing is played.</summary>
internal static class SoundSettingsChecks
{
    private sealed class NoStartup : ILogonStartup
    {
        public bool CanConfigure => false;
        public bool IsEnabled => false;
        public void SetEnabled(bool enabled) { }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    internal static async Task RunAsync(string root)
    {
        PackLibrary(Path.Combine(root, "sound-library"));
        Picker();
        await PageAsync(Path.Combine(root, "sound-page"));
        Console.WriteLine("PASS: sound packs, picker and Sounds page (silent).");
    }

    private static void PackLibrary(string root)
    {
        var library = new SoundPackLibrary(root);
        Check(library.List().Count == 0 && !Directory.Exists(Path.Combine(root, "sound-packs")), "Listing packs must not create files.");
        var sounds = new SoundSet().With(SoundCue.Hover, "glass/hover");
        var first = library.Save("  Mine ", sounds);
        var second = library.Save("Another", new());
        Check(first.Name == "Mine" && library.List().Select(pack => pack.Name).SequenceEqual(["Another", "Mine"])
            && library.List()[1].Sounds == sounds, "Saved packs must be listed by name with their sounds.");
        foreach (var name in new[] { "", " ", "mine", "glass", "Game Shelf", "custom", "a\nb", new string('x', 41) })
            Check(library.CheckName(name) is not null, $"The pack name '{name}' must be refused.");
        Check(library.CheckName("MINE", first.Id) is null, "A pack must be able to change the case of its own name.");
        Fails(() => library.Save("mine", new()));
        Fails(() => library.Rename(second.Id, "Mine"));
        foreach (var builtIn in new[] { "glass", "game-shelf", "../settings" })
        {
            Fails(() => library.Update(builtIn, new()));
            Fails(() => library.Rename(builtIn, "Changed"));
            Fails(() => library.Delete(builtIn));
        }
        library.Update(first.Id, new());
        library.Rename(first.Id, "Renamed");
        Check(library.List().Single(pack => pack.Id == first.Id) is { Name: "Renamed" } renamed && renamed.Sounds == new SoundSet(),
            "Update and rename must keep the pack's identity.");
        File.WriteAllText(Path.Combine(root, "sound-packs", second.Id + ".json"), "{ damaged");
        File.WriteAllText(Path.Combine(root, "sound-packs", "notes.json"), "{}");
        Check(library.List().Single().Id == first.Id, "A damaged pack must not hide the others.");
        library.Delete(first.Id);
        Check(library.List().Count == 0 && Directory.GetFiles(Path.Combine(root, "sound-packs")).Length == 2, "Delete must remove only its own pack.");

        static void Fails(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("An invalid sound pack change was accepted.");
        }
    }

    private static void Picker()
    {
        var played = new List<string>();
        var picker = new SoundPickerWindow("Hover", SoundCue.Hover, "glass/hover", played.Add);
        var list = (ListBox)picker.FindName("Sounds");
        var search = (TextBox)picker.FindName("Search");
        var packs = (ComboBox)picker.FindName("PackFilter");
        var use = (Button)picker.FindName("Use");
        SoundPickerWindow.Item[] Shown() => [.. list.Items.Cast<SoundPickerWindow.Item>()];
        Check(Shown().Length == 867 + 13 && Shown().Take(13).All(item => item.Group == "Suggested") && Shown()[13].Group != "Suggested",
            "The picker must list each pack's matching sound first, then every sound.");
        Check(picker.Selected == "glass/hover" && played.Count == 0, "The current sound must start selected without playing.");
        search.Text = "ZEN drop";
        Check(Shown().Length > 0 && Shown().All(item => item.Sound.PackName == "Zen") && played.Count == 0, "Search must match every word, silently.");
        list.SelectedItem = Shown().First(item => item.Sound.Id == "zen/drop");
        Check(played.SequenceEqual(["zen/drop"]) && picker.Selected == "zen/drop" && use.IsEnabled, "Selecting a sound must play it once.");
        search.Text = "no such sound";
        Check(!use.IsEnabled && picker.Selected is null, "An empty result must not be usable.");
        search.Text = "";
        packs.SelectedItem = "Glass";
        Check(Shown().Length == 73 && Shown().All(item => item.Sound.PackId == "glass") && played.Count == 1, "The pack filter must show one pack, silently.");
        picker.Close();
    }

    private static async Task PageAsync(string root)
    {
        var path = Path.Combine(root, "settings.json");
        var session = new SettingsSession(new JsonSettingsStore(path), new NoStartup());
        await session.LoadAsync();
        var played = new List<(string Sound, double Volume)>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new SettingsWindow(session, [], [], () => Task.CompletedTask, styleDataDirectory: root, previewSound: (sound, volume) => played.Add((sound, volume)));
        editor.Closed += (_, _) => closed.TrySetResult();
        var enabled = (CheckBox)editor.FindName("SoundEffectsEnabled");
        var category = (ListBoxItem)editor.FindName("SoundsCategory");
        var save = (Button)editor.FindName("Save");
        var view = (SoundSettingsView)editor.FindName("SoundsView");
        var packs = (ComboBox)view.FindName("Packs");
        var volume = (Slider)view.FindName("Volume");
        var questions = 0;
        var answer = false;
        string? name = null, picked = null;
        view.Confirm = (_, _, _) => { questions++; return answer; };
        view.AskName = (_, _, check) => name is not null && check(name) is null ? name : null;
        view.PickSound = (_, _, _) => picked;
        SoundEventRow Row(SoundCue cue) => view.Rows.Single(row => row.Cue == cue);
        string Selected() => ((SoundSettingsView.PackChoice)packs.SelectedItem).Label;
        void Select(string label) => packs.SelectedItem = packs.Items.Cast<SoundSettingsView.PackChoice>().Single(choice => choice.Label == label);
        bool Offered(string button) => ((Button)view.FindName(button)).Visibility == Visibility.Visible
            && ((WrapPanel)view.FindName("PackActions")).Visibility == Visibility.Visible;
        void Click(string button) => ((Button)(view.FindName(button) ?? editor.FindName(button))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task IdleAsync() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        async Task SaveAsync()
        {
            await IdleAsync();
            Check(save.IsEnabled, "A sound change must be savable.");
            Click("Save");
            for (var wait = 0; editor.IsSaving && wait < 500; wait++) await Task.Delay(10);
        }
        try
        {
            await IdleAsync();
            Check(enabled.IsChecked == false && category.Visibility == Visibility.Collapsed && !save.IsEnabled, "Sounds must start off, without their page.");
            editor.ShowCategory(SettingsCategory.Sounds);
            Check(view.Visibility == Visibility.Collapsed, "The Sounds page must not open while sounds are off.");
            enabled.IsChecked = true;
            Check(category.Visibility == Visibility.Visible && view.Visibility == Visibility.Collapsed, "Turning sounds on must offer the page without opening it.");
            editor.ShowCategory(SettingsCategory.Sounds);
            Check(view.Visibility == Visibility.Visible && Selected() == "Game Shelf" && packs.Items.Count == 13 && !Offered("SavePack")
                && Row(SoundCue.Hover).IsOn && !Row(SoundCue.DockShow).IsOn, "The page must show the default pack and switches.");

            volume.Value = 30;
            Select("Glass");
            Check(played.SequenceEqual([("glass/start", 30d)]) && questions == 0 && Row(SoundCue.MenuOpen).SoundName == "Glass · Open",
                "Choosing a pack must play its launch sound at the unsaved volume.");
            Row(SoundCue.Hover).IsOn = false;
            Check(Selected() == "Glass", "Switching an event off must not change the pack.");
            view.ChooseSound(Row(SoundCue.Launch));
            Check(Selected() == "Glass", "Cancelling the picker must change nothing.");
            picked = "zen/drop";
            view.ChooseSound(Row(SoundCue.Launch));
            Check(Selected() == "Custom (based on Glass)" && Offered("SavePack") && !Offered("UpdatePack") && !Offered("DeletePack")
                && SoundCatalog.Packs.Single(pack => pack.Id == "glass").Sounds.Launch == "glass/start", "Changing a sound must make a custom set and keep the pack.");
            Select("Arcade");
            Check(questions == 1 && Selected() == "Custom (based on Glass)", "Declining must keep the custom sounds.");
            await SaveAsync();
            var saved = (await new JsonSettingsStore(path).LoadAsync()).Settings;
            Check(saved is { SoundEffectsEnabled: true, SoundEffectsVolumePercent: 30, HoverSoundEnabled: false, SoundPack: "glass", Sounds.Launch: "zen/drop", Sounds.Hover: "glass/hover" },
                "Save must keep custom sounds without a pack.");

            name = "Glass";
            Click("SavePack");
            Check(new SoundPackLibrary(root).List().Count == 0, "A built-in name must be refused.");
            name = "Mine";
            Click("SavePack");
            Check(Selected() == "Mine" && new SoundPackLibrary(root).List().Single().Sounds == saved.Sounds && !Offered("SavePack") && Offered("RenamePack") && Offered("DeletePack"),
                "Saving a pack must store and select it at once.");
            Check(session.Current.SoundPack == "glass", "The active pack must wait for Save.");
            picked = "zen/open";
            view.ChooseSound(Row(SoundCue.MenuOpen));
            Check(Selected() == "Custom (based on Mine)" && Offered("SavePack") && Offered("UpdatePack")
                && new SoundPackLibrary(root).List().Single().Sounds == saved.Sounds, "Changing a saved pack must not overwrite it.");
            Click("UpdatePack");
            Check(Selected() == "Mine" && new SoundPackLibrary(root).List().Single().Sounds.MenuOpen == "zen/open", "Update must overwrite the pack when asked.");
            name = "Renamed";
            Click("RenamePack");
            Check(Selected() == "Renamed", "Rename must keep the pack selected.");
            Click("DeletePack");
            Check(new SoundPackLibrary(root).List().Count == 1, "Declining must keep the pack.");
            answer = true;
            Click("DeletePack");
            Check(new SoundPackLibrary(root).List().Count == 0 && Selected() == "Custom" && Row(SoundCue.MenuOpen).SoundName == "Zen · Open" && !Offered("UpdatePack"),
                "Deleting the active pack must keep its sounds.");
            await SaveAsync();
            Select("Arcade");
            Check(Selected() == "Arcade" && packs.Items.Count == 13, "Confirming must replace the custom sounds.");
            name = "Kept";
            picked = "zen/open";
            view.ChooseSound(Row(SoundCue.MenuOpen));
            Click("SavePack");
            Click("ResetSounds");
            Check(Selected() == "Game Shelf" && volume.Value == 50 && Row(SoundCue.Hover).IsOn && enabled.IsChecked == true
                && new SoundPackLibrary(root).List().Count == 1, "Reset must restore defaults and keep saved packs.");
            editor.ShowCategory(SettingsCategory.General);
            Click("ResetGeneralOptions");
            Check(enabled.IsChecked == false && category.Visibility == Visibility.Collapsed, "The General reset must turn sounds off and hide their page.");
            Click("Apply");
            await IdleAsync();
            Check(!session.Current.SoundEffectsEnabled, "Preview must carry sound options into the session.");
        }
        finally { editor.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        Check(session.Current is { SoundEffectsEnabled: true, SoundEffectsVolumePercent: 30, HoverSoundEnabled: false, Sounds.MenuOpen: "zen/open", Sounds.Launch: "zen/drop" },
            "Cancel must restore the saved sounds, even from a deleted pack.");
    }
}
