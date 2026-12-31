using Avalonia.Input;

namespace CryBits.Editor.Panels.Agent;

/// <summary>Reads the key and modifier names an agent sends.</summary>
internal static class EditorAgentKeys
{
    public static void ParseKey(string text, string modifiers, out Key key, out RawInputModifiers raw)
    {
        raw = ParseModifiers(modifiers);
        var name = text.Trim();
        var plus = name.LastIndexOf('+', StringComparison.Ordinal);
        if (plus > 0)
        {
            raw |= ParseModifiers(name[..plus]);
            name = name[(plus + 1)..].Trim();
        }

        if (!Enum.TryParse(name, ignoreCase: true, out key) || !Enum.IsDefined(key))
        {
            throw new InvalidOperationException($"not found: unknown key '{text}'.");
        }
    }

    private static RawInputModifiers ParseModifiers(string text)
    {
        var modifiers = RawInputModifiers.None;
        foreach (
            var part in text.Split(
                [' ', ',', '+'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            modifiers |= part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => RawInputModifiers.Control,
                "shift" => RawInputModifiers.Shift,
                "alt" or "option" => RawInputModifiers.Alt,
                "meta" or "cmd" or "command" or "win" => RawInputModifiers.Meta,
                _ => throw new InvalidOperationException($"not found: unknown modifier '{part}'."),
            };
        }

        return modifiers;
    }

    public static KeyModifiers ToKeyModifiers(RawInputModifiers raw)
    {
        var result = KeyModifiers.None;
        if (raw.HasFlag(RawInputModifiers.Control))
        {
            result |= KeyModifiers.Control;
        }

        if (raw.HasFlag(RawInputModifiers.Shift))
        {
            result |= KeyModifiers.Shift;
        }

        if (raw.HasFlag(RawInputModifiers.Alt))
        {
            result |= KeyModifiers.Alt;
        }

        if (raw.HasFlag(RawInputModifiers.Meta))
        {
            result |= KeyModifiers.Meta;
        }

        return result;
    }
}
