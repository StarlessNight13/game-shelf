using System.Windows;
using GameShelf.Core.Discovery;
using Microsoft.Win32;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

public partial class MetadataWindow : Window
{
    private readonly SettingsSession _session;
    private readonly GameEntry _original;
    private readonly Action _applied;
    private string? _selected;
    public bool IsSaving { get; private set; }

    public MetadataWindow(SettingsSession session, GameEntry original, Action applied)
    {
        InitializeComponent();
        _session = session; _original = original; _applied = applied;
        var metadata = session.Current.Metadata.GetValueOrDefault(original.Id);
        GameTitle.Text = metadata?.Title ?? original.Title;
        Notes.Text = metadata?.Notes ?? "";
        Source.Text = original.Platform + " · " + (original.IsDemo ? "Demo case" : original.Installation?.SourceId ?? "Local library");
        if (original.IsDemo || original.Installation is null) LaunchOptions.Visibility = Visibility.Collapsed;
        else ShowTarget(session.Current.ExecutableOverrides.GetValueOrDefault(original.Id));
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
            if (_selected is not null && _selected != _session.Current.ExecutableOverrides.GetValueOrDefault(_original.Id))
            {
                try { _selected = await ManualGameLibrarySource.ValidateExecutableAsync(_selected); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Status.Text = ex is System.IO.InvalidDataException ? ex.Message : "Choose an accessible local Windows executable (.exe).";
                    return;
                }
            }
            await _session.UpdateAsync(current =>
            {
                var overrides = new Dictionary<string, GameMetadata>(current.Metadata, StringComparer.Ordinal);
                if (metadata.Title == _original.Title && metadata.Notes.Length == 0) overrides.Remove(_original.Id);
                else { metadata.Validate(); overrides[_original.Id] = metadata; }
                var paths = new Dictionary<string, string>(current.ExecutableOverrides, StringComparer.Ordinal);
                if (_selected is null) paths.Remove(_original.Id);
                else paths[_original.Id] = _selected;
                return current with { Metadata = overrides, ExecutableOverrides = paths };
            }, updateStartup: false);
            _applied();
            IsSaving = false;
            DialogResult = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is System.IO.InvalidDataException ? exception.Message : "Metadata could not be saved. Previous values were retained; check access to the settings folder."; }
        finally { IsSaving = false; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = LaunchOptions.IsEnabled = true; }
    }
}
