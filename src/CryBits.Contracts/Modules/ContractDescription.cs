using System.Text;

namespace CryBits.Contracts.Modules;

/// <summary>Describes a contract type in words, for the hash two programs compare.</summary>
public static class ContractDescription
{
    /// <summary>Kind, number, name and every field with its type, all the way down.</summary>
    public static string Line(string kind, ushort number, string name, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var text = new StringBuilder().Append(kind).Append(' ').Append(number).Append(' ').Append(name).Append(' ');
        _ = TypeShape.Describe(type, text);
        return text.ToString();
    }
}
