using System.Text.Json;

namespace CryBits.Contracts.Modules;

/// <summary>
/// How a module component is written for a save or for its owner's client: JSON by field name, so a new
/// field reads as its default in old data.
/// </summary>
public static class ModuleData
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { IncludeFields = true };

    /// <summary>The component as JSON.</summary>
    public static byte[] Write<T>(in T value)
        where T : unmanaged => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    /// <summary>Reads a component.</summary>
    /// <returns>False when the bytes are not this component.</returns>
    public static bool TryRead<T>(ReadOnlySpan<byte> json, out T value)
        where T : unmanaged
    {
        try
        {
            value = JsonSerializer.Deserialize<T>(json, Options);
            return true;
        }
        catch (Exception exception) when (
            exception is JsonException or NotSupportedException or ArgumentException)
        {
            value = default;
            return false;
        }
    }
}
