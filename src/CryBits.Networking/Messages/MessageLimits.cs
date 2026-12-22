using System.Collections.Immutable;
using System.Text;

namespace CryBits.Networking.Messages;

/// <summary>A message with limits below what the wire itself allows. Checked both ways.</summary>
internal interface IBoundedMessage
{
    /// <summary>What is over its limit, or null.</summary>
    string? Violation();
}

internal static class MessageLimits
{
    /// <summary>The character slots of an account.</summary>
    private const int CharacterSlots = 8;

    public static string? Text(string? value, int maximumBytes) =>
        Encoding.UTF8.GetByteCount(value ?? "") > maximumBytes ? $"A text is over {maximumBytes} bytes." : null;

    public static string? Characters(ImmutableArray<CharacterSummary> value) =>
        !value.IsDefault && value.Length > CharacterSlots ? $"More than {CharacterSlots} characters." : null;
}
