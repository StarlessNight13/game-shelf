using System.Text;

namespace GameShelf.Core.Discovery;

/// <summary>A bounded reader of the text subset used by Steam installation manifests.</summary>
internal sealed record ValveKeyValues(string? Value, Dictionary<string, ValveKeyValues> Children)
{
    private static readonly Dictionary<string, ValveKeyValues> EmptyChildren = new(StringComparer.OrdinalIgnoreCase);

    public ValveKeyValues? this[string key] => Children.GetValueOrDefault(key);
    public string? Text(string key) => this[key]?.Value;

    /// <param name="allowDuplicates">Keep the first of equal keys, for files where an unrelated repeat must not matter.</param>
    public static ValveKeyValues Parse(string text, bool allowDuplicates = false)
    {
        var position = 0;
        var value = new StringBuilder();
        string? Token()
        {
            while (position < text.Length)
            {
                if (char.IsWhiteSpace(text[position]) || text[position] == '\uFEFF') { position++; continue; }
                if (text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/')
                {
                    while (position < text.Length && text[position] != '\n') position++;
                    continue;
                }
                break;
            }
            if (position == text.Length) return null;
            var first = text[position++];
            if (first == '{') return "{";
            if (first == '}') return "}";
            value.Clear();
            if (first == '"')
            {
                while (position < text.Length)
                {
                    var current = text[position++];
                    if (current == '"') return value.ToString();
                    if (current == '\\' && position < text.Length && text[position] is '\\' or '"')
                        current = text[position++];
                    value.Append(current);
                }
                throw new InvalidDataException("Unclosed quoted token.");
            }
            value.Append(first);
            while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not '{' and not '}' and not '"')
                value.Append(text[position++]);
            return value.ToString();
        }

        ValveKeyValues Read(int depth)
        {
            if (depth > 32) throw new InvalidDataException("KeyValues nesting exceeds limit.");
            var children = new Dictionary<string, ValveKeyValues>(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                var key = Token();
                if (key is null)
                {
                    if (depth != 0) throw new InvalidDataException("Unclosed object.");
                    return new(null, children);
                }
                if (key == "}")
                {
                    if (depth == 0) throw new InvalidDataException("Unexpected closing brace.");
                    return new(null, children);
                }
                if (key == "{" || key.StartsWith('#')) throw new InvalidDataException("Unsupported KeyValues directive.");
                var next = Token() ?? throw new InvalidDataException("Missing value.");
                if (next == "}") throw new InvalidDataException("Missing value.");
                var node = next == "{" ? Read(depth + 1) : new ValveKeyValues(next, EmptyChildren);
                if (!children.TryAdd(key, node) && !allowDuplicates) throw new InvalidDataException("Ambiguous duplicate key.");
            }
        }
        return Read(0);
    }
}
