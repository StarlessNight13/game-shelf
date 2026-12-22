using System.Windows;
using GameShelf.App.Controls;
using GameShelf.Core.Discovery;
using Microsoft.Win32;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

public partial class MetadataWindow : Window
{
    private readonly GameEntry _original;
    private readonly Func<UserSettings> _current;
    private readonly Func<bool> _canSave;
    private readonly Func<GameMetadata?, string?, Task> _commit;
    private string? _selected;
    public bool IsSaving { get; private set; }

    /// <summary>Saves straight to the settings file; used from the shelf menu.</summary>
    public MetadataWindow(SettingsSession session, GameEntry original, Action applied)
        : this(original, () => session.Current, () => session.Loaded.CanSave, async (metadata, executable) =>
        {
            await session.UpdateAsync(current =>
            {
                var overrides = new Dictionary<string, GameMetadata>(current.Metadata, StringComparer.Ordinal);
                if (metadata is null) overrides.Remove(original.Id);
                else overrides[original.Id] = metadata;
                var paths = new Dictionary<string, string>(current.ExecutableOverrides, StringComparer.Ordinal);
                if (executable is null) paths.Remove(original.Id);
                else paths[original.Id] = executable;
                return current with { Metadata = overrides, ExecutableOverrides = paths };
            }, updateStartup: false);
            applied();
        })
    { }

    /// <summary>Hands the result to an open settings draft instead of saving it.</summary>
    /// <param name="commit">Receives the display override (null for the original) and the chosen executable (null for the default).</param>
    internal MetadataWindow(UserSettings draft, GameEntry original, Action<GameMetadata?, string?> commit)
        : this(original, () => draft, () => true, (metadata, executable) => { commit(metadata, executable); return Task.CompletedTask; })
    {
        Status.Text = "Kept with your other settings changes: Save keeps it, Cancel discards it.";
        Save.Content = "Done";
    }

    private MetadataWindow(GameEntry original, Func<UserSettings> current, Func<bool> canSave, Func<GameMetadata?, string?, Task> commit)
    {
        InitializeComponent();
        WindowTitleBarChrome.Attach(this);
        _original = original; _current = current; _canSave = canSave; _commit = commit;
        var metadata = current().Metadata.GetValueOrDefault(original.Id);
        GameTitle.Text = metadata?.Title ?? original.Title;
        Notes.Text = metadata?.Notes ?? "";
        Source.Text = original.Platform + " · " + (original.IsDemo ? "Demo case" : original.Installation?.SourceId ?? "Local library");
        if (original.IsDemo || original.Installation is null) LaunchOptions.Visibility = Visibility.Collapsed;
        else ShowTarget(current().ExecutableOverrides.GetValueOrDefault(original.Id));
        Loaded += (_, _) => { GameTitle.Focus(); GameTitle.SelectAll(); };
        Closing += (_, e) => { if (IsSaving) e.Cancel = true; };
    }

    private void ShowTarget(string? path)
    {
        _selected = path;
        Executable.Text = path ?? _original.Installation?.UserSelectedExecutable ?? $"Default ({_original.Platform})";
        Executable.CaretIndex = Executable.Text.Length;
    }

    private void Default_Click(object sender, RoutedEventArgs e) => ShowTarget(null);

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "Choose a trusted game executable",
            Filter = "Windows executable (*.exe)|*.exe",
            InitialDirectory = System.IO.Path.GetDirectoryName(_selected) ?? _original.Installation?.InstallDirectory ?? ""
        };
        if (picker.ShowDialog(this) == true) ShowTarget(picker.FileName);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    { GameTitle.Text = _original.Title; Notes.Clear(); }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (IsSaving) return;
        IsSaving = true; Save.IsEnabled = Reset.IsEnabled = LaunchOptions.IsEnabled = false;
        try
        {
            var metadata = new GameMetadata(GameTitle.Text.Trim(), Notes.Text);
            if (_selected is not null && _selected != _current().ExecutableOverrides.GetValueOrDefault(_original.Id))
            {
                try { _selected = await ManualGameLibrarySource.ValidateExecutableAsync(_selected); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Status.Text = ex is System.IO.InvalidDataException ? ex.Message : "Choose an accessible local Windows executable (.exe).";
                    return;
                }
            }
            GameMetadata? changed = null;
            if (metadata.Title != _original.Title || metadata.Notes.Length != 0) { metadata.Validate(); changed = metadata; }
            await _commit(changed, _selected);
            IsSaving = false;
            // A dialog that was never shown (tests) has no result to set.
            if (IsVisible) DialogResult = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is System.IO.InvalidDataException ? exception.Message : "Metadata could not be saved. Previous values were retained; check access to the settings folder."; }
        finally { IsSaving = false; Save.IsEnabled = _canSave(); Reset.IsEnabled = LaunchOptions.IsEnabled = true; }
    }
}
