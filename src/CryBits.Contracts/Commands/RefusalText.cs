using System.Runtime.InteropServices;
using System.Text;

namespace CryBits.Contracts.Commands;

/// <summary>
/// The localization key of a game's own refusal, held by value so an event can carry it: up to 64 UTF-8 bytes
/// in eight plain numbers, which is all the wire code can rebuild.
/// </summary>
public readonly record struct RefusalText(
    ulong Part0,
    ulong Part1,
    ulong Part2,
    ulong Part3,
    ulong Part4,
    ulong Part5,
    ulong Part6,
    ulong Part7
)
{
    /// <summary>The longest key, in UTF-8 bytes.</summary>
    public const int Capacity = 64;

    /// <summary>Holds a key.</summary>
    /// <param name="key">The localization key.</param>
    /// <exception cref="ArgumentException">The key is longer than <see cref="Capacity"/> bytes.</exception>
    public static RefusalText From(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Span<ulong> parts = stackalloc ulong[Capacity / sizeof(ulong)];
        parts.Clear();
        if (!Encoding.UTF8.TryGetBytes(key, MemoryMarshal.AsBytes(parts), out _))
        {
            throw new ArgumentException($"The text key '{key}' is longer than {Capacity} bytes.", nameof(key));
        }

        return new RefusalText(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5], parts[6], parts[7]);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        ReadOnlySpan<ulong> parts = [Part0, Part1, Part2, Part3, Part4, Part5, Part6, Part7];
        var bytes = MemoryMarshal.AsBytes(parts);
        var end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
