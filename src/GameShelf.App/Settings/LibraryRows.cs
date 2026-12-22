using System.ComponentModel;
using System.Runtime.CompilerServices;
using GameShelf.Core.Catalog;

namespace GameShelf.App.Settings;

/// <summary>Base for the row models of the Library page.</summary>
internal abstract class LibraryBindable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    protected void Notify(string? name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>One game in the order list. Order and visibility are draft values; the rest describes the library.</summary>
internal sealed class LibraryGameRow(string id) : LibraryBindable
{
    private string _title = id;
    private string _source = "";
    private bool _isFound;
    private bool _isManual;
    private bool _visible = true;
    private string? _moveBlocked;

    public string Id { get; } = id;
    public string Title { get => _title; set { if (Set(ref _title, value)) NotifyText(); } }
    public string Source { get => _source; set { if (Set(ref _source, value)) NotifyText(); } }
    public bool IsFound { get => _isFound; set { if (Set(ref _isFound, value)) NotifyText(); } }
    public bool IsManual { get => _isManual; set => Set(ref _isManual, value); }
    public bool Visible { get => _visible; set { if (Set(ref _visible, value)) NotifyText(); } }
    /// <summary>Why the row cannot be moved right now; null when it can.</summary>
    public string? MoveBlocked
    {
        get => _moveBlocked;
        set
        {
            if (!Set(ref _moveBlocked, value)) return;
            Notify(nameof(CanMove));
            Notify(nameof(MoveUpToolTip));
            Notify(nameof(MoveDownToolTip));
        }
    }

    public bool CanMove => MoveBlocked is null;
    public string MoveUpToolTip => MoveBlocked ?? "Move up (Alt+Up)";
    public string MoveDownToolTip => MoveBlocked ?? "Move down (Alt+Down)";
    public string Detail => string.Join(" · ", new[] { Source, IsFound ? null : "Not found", Visible ? null : "Hidden" }
        .Where(part => !string.IsNullOrEmpty(part)));
    public string EyeGlyph => Visible ? "\uE7B3" : "\uED1A";
    public string EyeToolTip => Visible ? "Shown on the shelf. Hide (Space)" : "Hidden from the shelf. Show (Space)";
    public string EyeName => (Visible ? "Hide " : "Show ") + Title;
    public string AutomationName => Title + ", " + Detail;
    /// <summary>The internal id is only useful when the game is gone and has no better name.</summary>
    public string ToolTip => IsFound ? Title : Title + "\n" + Id;

    private void NotifyText()
    {
        Notify(nameof(Detail));
        Notify(nameof(EyeGlyph));
        Notify(nameof(EyeToolTip));
        Notify(nameof(EyeName));
        Notify(nameof(AutomationName));
        Notify(nameof(ToolTip));
    }

    public override string ToString() => AutomationName;

    public static string SourceName(string? sourceId) => sourceId?.ToLowerInvariant() switch
    {
        "steam" => "Steam",
        "epic" => "Epic Games",
        "xbox" => "Xbox",
        "manual" => "Added by you",
        "demo" => "Demo shelf",
        null or "" => "Unknown source",
        _ => char.ToUpperInvariant(sourceId[0]) + sourceId[1..]
    };

    public static string SourceOf(GameEntry game) => game.IsDemo ? "Demo · " + SourceName(game.Platform.ToLowerInvariant())
        : SourceName(game.Installation?.SourceId ?? game.Platform.ToLowerInvariant());

    public static bool IsManualEntry(GameEntry game) =>
        game.Installation?.SourceId == "manual" || game.Id.StartsWith("manual:", StringComparison.Ordinal);

    /// <summary>Name and source for a saved id that no current game has.</summary>
    public static (string Title, string Source) Absent(string id)
    {
        if (id.StartsWith("demo-", StringComparison.Ordinal)) return ("Demo case " + id[5..], "Demo shelf");
        var colon = id.IndexOf(':');
        if (colon <= 0 || colon == id.Length - 1) return (id, "");
        var source = SourceName(id[..colon]);
        var rest = id[(colon + 1)..];
        // Hashes say nothing to a person; a store number, code name or package name can.
        if (id.StartsWith("xbox:", StringComparison.Ordinal)) rest = rest.Split('_', '!')[0];
        var hashed = id.StartsWith("manual:", StringComparison.Ordinal) || rest.Length > 40
            || (rest.Length >= 16 && rest.All(char.IsAsciiHexDigit));
        if (hashed) return ("Unknown game", source);
        return (rest.All(char.IsAsciiDigit) ? source + " game " + rest : rest, source);
    }
}

/// <summary>One source in the Sources group: a name, one status line and any further messages.</summary>
internal sealed class LibrarySourceRow(string id) : LibraryBindable
{
    private string _status = "";
    private LibraryIssueSeverity _severity = LibraryIssueSeverity.Information;
    private IReadOnlyList<string> _more = [];
    private bool _expanded;
    private bool _canAdd;

    public string Id { get; } = id;
    public string Name { get; } = LibraryGameRow.SourceName(id);
    public string Glyph => Id == "manual" ? "\uE8E5" : "\uE7FC";
    public bool IsManual => Id == "manual";
    public bool CanAdd { get => _canAdd; set => Set(ref _canAdd, value); }
    public bool ShowDivider { get; init; } = true;
    public string Status { get => _status; private set => Set(ref _status, value); }
    /// <summary>Information means no status glyph.</summary>
    public LibraryIssueSeverity Severity
    {
        get => _severity;
        private set
        {
            if (!Set(ref _severity, value)) return;
            Notify(nameof(HasProblem));
            Notify(nameof(StatusGlyph));
            Notify(nameof(SeverityName));
        }
    }
    public bool HasProblem => Severity != LibraryIssueSeverity.Information;
    public string StatusGlyph => Severity == LibraryIssueSeverity.Error ? "\uE783" : "\uE7BA";
    public string SeverityName => Severity == LibraryIssueSeverity.Error ? "Error" : "Warning";
    public IReadOnlyList<string> More
    {
        get => _more;
        private set
        {
            if (_more.SequenceEqual(value)) return;
            _more = value;
            Notify(nameof(More));
            Notify(nameof(HasMore));
            Notify(nameof(MoreLabel));
        }
    }
    public bool HasMore => More.Count > 0;
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value)) Notify(nameof(MoreLabel)); } }
    public string MoreLabel => Expanded ? "Hide messages" : More.Count == 1 ? "1 more message" : $"{More.Count} more messages";

    public void ShowText(string status)
    {
        Status = status;
        Severity = LibraryIssueSeverity.Information;
        More = [];
    }

    /// <summary>The count and the most severe message make the status line; every other distinct message stays reachable.</summary>
    public void ShowReport(LibraryProviderReport report)
    {
        var noun = Id == "demo" ? "demo case" : "game";
        var count = report.GameCount == 0 ? "No games found" : report.GameCount == 1 ? "1 " + noun : $"{report.GameCount} {noun}s";
        var messages = report.Issues.GroupBy(issue => issue.Code)
            .Select(group => (Severity: group.Max(issue => issue.Severity),
                Text: group.First().Message + (group.Count() > 1 ? $" ({group.Count()})" : "")))
            .OrderByDescending(message => message.Severity).ToArray();
        if (messages.Length == 0) { ShowText(count); return; }
        Severity = messages[0].Severity;
        // "No games found" adds nothing next to the reason.
        Status = report.GameCount == 0 && HasProblem ? messages[0].Text : count + " · " + messages[0].Text;
        More = messages.Skip(1).Select(message => message.Text).ToArray();
    }
}
