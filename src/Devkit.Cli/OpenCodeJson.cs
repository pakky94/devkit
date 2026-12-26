using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Edit only the requested property, preserving the rest of the JSONC.
internal static class OpenCodeJson
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    internal static string? Find(string text, string[] path)
    {
        var location = Locate(text, path);
        return location.Depth == path.Length ? Slice(text, location.Start, location.End) : null;
    }

    internal static string Set(string text, string[] path, string value, string newline)
    {
        var location = Locate(text, path);
        var depth = location.Depth;
        var indentation = new string(' ', depth * 2);
        var node = JsonNode.Parse(value);
        for (var i = path.Length - 1; i >= depth; i--)
            node = new JsonObject { [path[i]] = node };
        var formatted = node!.ToJsonString(Indented);
        if (depth == path.Length)
            return Replace(text, location.Start, location.End, formatted.Replace("\n", newline + indentation));

        // The surrounding object is already in the file; insert only the properties inside it.
        var properties = formatted[2..^2].Replace("\n", newline + indentation);
        var insertion = newline + indentation + properties + (location.HasProperties ? "," : newline + indentation);
        return Replace(text, location.Start + 1, location.Start + 1, insertion);
    }

    internal static string Remove(string text, string[] path)
    {
        var location = Locate(text, path);
        if (location.Depth != path.Length)
            return text;

        var bytes = Encoding.UTF8.GetBytes(text);
        var start = location.PropertyStart;
        var end = location.End;
        // Prefer the comma after the property, including a trailing comma. A last
        // property without a trailing comma instead needs its preceding comma removed.
        var comma = CommaAfter(bytes, end);
        if (comma >= 0 && bytes.AsSpan(end, comma - end).IndexOfAnyExcept(" \t\r\n"u8) < 0)
        {
            end = comma + 1;
            comma = -1;
        }
        else if (comma < 0 && location.PreviousValueEnd >= 0)
        {
            comma = CommaAfter(bytes, location.PreviousValueEnd);
        }

        // Remove the property line too when it contains only indentation and the property.
        var lineStart = bytes.AsSpan(0, start).LastIndexOf((byte)'\n') + 1;
        var lineEnd = end;
        while (lineEnd < bytes.Length && bytes[lineEnd] is (byte)' ' or (byte)'\t' or (byte)'\r')
            lineEnd++;
        if (lineEnd < bytes.Length && bytes[lineEnd] == (byte)'\n' &&
            bytes.AsSpan(lineStart, start - lineStart).IndexOfAnyExcept((byte)' ', (byte)'\t') < 0)
        {
            start = lineStart;
            end = lineEnd + 1;
        }

        if (comma >= end)
            text = Replace(text, comma, comma + 1, "");
        text = Replace(text, start, end, "");
        return comma >= 0 && comma < start ? Replace(text, comma, comma + 1, "") : text;
    }

    private static int CommaAfter(ReadOnlySpan<byte> bytes, int position)
    {
        while (position < bytes.Length)
        {
            var value = bytes[position++];
            if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                continue;
            if (value == (byte)',')
                return position - 1;
            if (value != (byte)'/' || position == bytes.Length)
                return -1;
            if (bytes[position] == (byte)'/')
            {
                var newline = bytes[position..].IndexOfAny((byte)'\r', (byte)'\n');
                if (newline < 0)
                    return -1;
                position += newline + 1;
            }
            else
            {
                // Locate has already validated the JSONC, so this is a complete block comment.
                position += bytes[position..].IndexOf("*/"u8) + 2;
            }
        }
        return -1;
    }

    private static Location Locate(string text, string[] path)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        reader.Read();
        var location = Locate(ref reader, path, 0);
        if (reader.Read())
            throw new JsonException("Expected a single OpenCode configuration object.");
        return location;
    }

    private static Location Locate(ref Utf8JsonReader reader, string[] path, int depth)
    {
        var start = (int)reader.TokenStartIndex;
        if (depth == path.Length)
        {
            reader.Skip();
            return new Location(start, (int)reader.BytesConsumed, depth, false);
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected an OpenCode configuration object at '{string.Join('.', path.Take(depth))}'.");

        Location? found = null;
        var hasProperties = false;
        var previousValueEnd = -1;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            hasProperties = true;
            var propertyStart = (int)reader.TokenStartIndex;
            var matches = reader.ValueTextEquals(path[depth]);
            reader.Read();
            if (matches)
            {
                if (found is not null)
                    throw new JsonException($"Duplicate OpenCode configuration property '{path[depth]}'.");
                var child = Locate(ref reader, path, depth + 1);
                found = depth + 1 == path.Length
                    ? child with { PropertyStart = propertyStart, PreviousValueEnd = previousValueEnd }
                    : child;
            }
            else
                reader.Skip();
            previousValueEnd = (int)reader.BytesConsumed;
        }
        return found ?? new Location(start, start, depth, hasProperties);
    }

    private static string Slice(string text, int start, int end) =>
        Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text).AsSpan(start, end - start));

    private static string Replace(string text, int start, int end, string replacement)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var charStart = Encoding.UTF8.GetCharCount(bytes.AsSpan(0, start));
        var charEnd = Encoding.UTF8.GetCharCount(bytes.AsSpan(0, end));
        return string.Concat(text.AsSpan(0, charStart), replacement, text.AsSpan(charEnd));
    }

    private readonly record struct Location(int Start, int End, int Depth, bool HasProperties,
        int PropertyStart = -1, int PreviousValueEnd = -1);
}
