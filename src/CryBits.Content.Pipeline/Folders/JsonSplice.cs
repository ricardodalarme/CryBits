using System.Text.Json;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>
/// Finds the bytes of one value in a JSON text, so a changed number or string can be replaced without
/// reformatting the rest of a file a person wrote.
/// </summary>
internal static class JsonSplice
{
    /// <summary>Finds a value by its path of property names and array indexes.</summary>
    internal static bool TryLocate(byte[] json, IReadOnlyList<object> path, out int start, out int length)
    {
        start = 0;
        length = 0;
        var offset = json.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var reader = new Utf8JsonReader(
            json.AsSpan(offset),
            new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }
        );
        if (!reader.Read())
        {
            return false;
        }

        foreach (var segment in path)
        {
            if (segment is string name && reader.TokenType == JsonTokenType.StartObject)
            {
                var found = false;
                while (!found && reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    found = reader.ValueTextEquals(name);
                    reader.Read();
                    if (!found)
                    {
                        reader.Skip();
                    }
                }

                if (!found)
                {
                    return false;
                }
            }
            else if (segment is int index && reader.TokenType == JsonTokenType.StartArray)
            {
                for (var i = 0; i <= index; i++)
                {
                    if (!reader.Read() || reader.TokenType == JsonTokenType.EndArray)
                    {
                        return false;
                    }

                    if (i < index)
                    {
                        reader.Skip();
                    }
                }
            }
            else
            {
                return false;
            }
        }

        start = offset + (int)reader.TokenStartIndex;
        reader.Skip();
        length = offset + (int)reader.BytesConsumed - start;
        return true;
    }
}
