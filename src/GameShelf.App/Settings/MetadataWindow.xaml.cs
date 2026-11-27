using System.Windows;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

public partial class MetadataWindow : Window
{
    private readonly SettingsSession _session;
    private readonly GameEntry _original;
    private readonly Action _applied;
    public bool IsSaving { get; private set; }

    public MetadataWindow(SettingsSession session, GameEntry original, Action applied)
    {
        InitializeComponent();
        _session = session; _original = original; _applied = applied;
        var metadata = session.Current.Metadata.GetValueOrDefault(original.Id);
        GameTitle.Text = metadata?.Title ?? original.Title;
        Notes.Text = metadata?.Notes ?? "";
        Source.Text = original.Platform + " · " + (original.IsDemo ? "Demo case" : original.Installation?.SourceId ?? "Local library");
        Loaded += (_, _) => { GameTitle.Focus(); GameTitle.SelectAll(); };
        Closing += (_, e) => { if (IsSaving) e.Cancel = true; };
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    { GameTitle.Text = _original.Title; Notes.Clear(); }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (IsSaving) return;
        IsSaving = true; Save.IsEnabled = Reset.IsEnabled = false;
        try
        {
            var metadata = new GameMetadata(GameTitle.Text.Trim(), Notes.Text);
            await _session.UpdateAsync(current =>
            {
                var overrides = new Dictionary<string, GameMetadata>(current.Metadata, StringComparer.Ordinal);
                if (metadata.Title == _original.Title && metadata.Notes.Length == 0) overrides.Remove(_original.Id);
                else { metadata.Validate(); overrides[_original.Id] = metadata; }
                return current with { Metadata = overrides };
            }, updateStartup: false);
            _applied();
            IsSaving = false;
            DialogResult = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { Status.Text = exception is System.IO.InvalidDataException ? exception.Message : "Metadata could not be saved. Previous values were retained; check access to the settings folder."; }
        finally { IsSaving = false; Save.IsEnabled = _session.Loaded.CanSave; Reset.IsEnabled = true; }
    }
}
