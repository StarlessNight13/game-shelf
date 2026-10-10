namespace GameShelf.Core.Settings;

/// <summary>Local display text only. Installation identities and launch targets cannot be edited here.</summary>
public sealed record GameMetadata(string Title, string Notes = "")
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 200 || Title.Any(char.IsControl)
            || Notes is null || Notes.Length > 2000 || Notes.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t'))
            throw new InvalidDataException("Use a title of 1–200 characters and notes of at most 2,000 characters.");
    }
}
