using System;
using System.Collections.Generic;

namespace CryBits.CodeGen.Generation;

/// <summary>A single member of a generated protocol enum.</summary>
internal sealed class ProtocolEnumMember
{
    /// <summary>Initializes an enum member.</summary>
    /// <param name="name">C# member name.</param>
    /// <param name="value">Wire value.</param>
    internal ProtocolEnumMember(string name, int value)
    {
        Name = name;
        Value = value;
    }

    /// <summary>C# member name.</summary>
    internal string Name { get; }

    /// <summary>Wire value.</summary>
    internal int Value { get; }
}

/// <summary>An enum declaration lowered to its generated form.</summary>
internal sealed class ProtocolEnum
{
    /// <summary>Initializes a generated enum.</summary>
    /// <param name="name">C# type name.</param>
    /// <param name="members">Members in source order.</param>
    /// <param name="underlyingType">C# keyword of the smallest lossless underlying type.</param>
    internal ProtocolEnum(string name, IReadOnlyList<ProtocolEnumMember> members, string underlyingType)
    {
        Name = name;
        Members = members;
        UnderlyingType = underlyingType;
    }

    /// <summary>C# type name.</summary>
    internal string Name { get; }

    /// <summary>Members in source order.</summary>
    internal IReadOnlyList<ProtocolEnumMember> Members { get; }

    /// <summary>C# keyword of the underlying type: <c>byte</c>, <c>ushort</c>, or <c>int</c>.</summary>
    internal string UnderlyingType { get; }

    /// <summary>Name of the generated definedness helper type.</summary>
    internal string WireTypeName => Name + "Wire";

    /// <summary>Name of the generated read helper used for the underlying width.</summary>
    internal string ReadMethod
    {
        get
        {
            if (UnderlyingType == "byte")
            {
                return "ReadU8";
            }

            return UnderlyingType == "ushort" ? "ReadU16" : "ReadI32";
        }
    }

    /// <summary>Name of the generated write helper used for the underlying width.</summary>
    internal string WriteMethod
    {
        get
        {
            if (UnderlyingType == "byte")
            {
                return "WriteU8";
            }

            return UnderlyingType == "ushort" ? "WriteU16" : "WriteI32";
        }
    }
}

/// <summary>A payload field lowered to its generated property.</summary>
internal sealed class ProtocolField
{
    /// <summary>Initializes a generated field.</summary>
    /// <param name="id">Field id.</param>
    /// <param name="schemaName">Field name as written in the schema.</param>
    /// <param name="propertyName">Generated C# property name.</param>
    /// <param name="parameterName">Generated C# constructor parameter name.</param>
    /// <param name="type">Schema type reference.</param>
    /// <param name="csharpType">Generated C# type name.</param>
    internal ProtocolField(
        int id,
        string schemaName,
        string propertyName,
        string parameterName,
        CryBits.Protocol.Schema.Model.TypeReference type,
        string csharpType)
    {
        Id = id;
        SchemaName = schemaName;
        PropertyName = propertyName;
        ParameterName = parameterName;
        Type = type;
        CSharpType = csharpType;
    }

    /// <summary>Field id.</summary>
    internal int Id { get; }

    /// <summary>Field name as written in the schema.</summary>
    internal string SchemaName { get; }

    /// <summary>Generated C# property name.</summary>
    internal string PropertyName { get; }

    /// <summary>Generated C# constructor parameter name.</summary>
    internal string ParameterName { get; }

    /// <summary>Schema type reference.</summary>
    internal CryBits.Protocol.Schema.Model.TypeReference Type { get; }

    /// <summary>Generated C# type name.</summary>
    internal string CSharpType { get; }
}

/// <summary>A struct declaration lowered to its generated payload type.</summary>
internal sealed class ProtocolStruct
{
    /// <summary>Initializes a generated struct.</summary>
    /// <param name="name">C# type name.</param>
    /// <param name="fields">Fields ordered by ascending field id.</param>
    internal ProtocolStruct(string name, IReadOnlyList<ProtocolField> fields)
    {
        Name = name;
        Fields = fields;
    }

    /// <summary>C# type name.</summary>
    internal string Name { get; }

    /// <summary>Fields ordered by ascending field id.</summary>
    internal IReadOnlyList<ProtocolField> Fields { get; }
}

/// <summary>A message declaration lowered to its generated payload type.</summary>
internal sealed class ProtocolMessage
{
    /// <summary>Initializes a generated message.</summary>
    /// <param name="name">C# type name.</param>
    /// <param name="id">Wire id.</param>
    /// <param name="channel">Routing channel name as written in the schema.</param>
    /// <param name="fields">Fields ordered by ascending field id.</param>
    internal ProtocolMessage(string name, int id, string channel, IReadOnlyList<ProtocolField> fields)
    {
        Name = name;
        Id = id;
        Channel = channel;
        Fields = fields;
    }

    /// <summary>C# type name.</summary>
    internal string Name { get; }

    /// <summary>Wire id.</summary>
    internal int Id { get; }

    /// <summary>Routing channel name as written in the schema.</summary>
    internal string Channel { get; }

    /// <summary>Fields ordered by ascending field id.</summary>
    internal IReadOnlyList<ProtocolField> Fields { get; }
}

/// <summary>The complete lowered protocol: enums, structs, messages, and the schema hash.</summary>
internal sealed class ProtocolModel
{
    /// <summary>Initializes a protocol model.</summary>
    /// <param name="enums">Enums ordered by name.</param>
    /// <param name="structs">Structs ordered by name.</param>
    /// <param name="messages">Messages ordered by id.</param>
    /// <param name="hashHex">Lowercase SHA-256 of the canonical schema text.</param>
    internal ProtocolModel(
        IReadOnlyList<ProtocolEnum> enums,
        IReadOnlyList<ProtocolStruct> structs,
        IReadOnlyList<ProtocolMessage> messages,
        string hashHex)
    {
        Enums = enums;
        Structs = structs;
        Messages = messages;
        HashHex = hashHex;
    }

    /// <summary>Enums ordered by name.</summary>
    internal IReadOnlyList<ProtocolEnum> Enums { get; }

    /// <summary>Structs ordered by name.</summary>
    internal IReadOnlyList<ProtocolStruct> Structs { get; }

    /// <summary>Messages ordered by id, then name.</summary>
    internal IReadOnlyList<ProtocolMessage> Messages { get; }

    /// <summary>Lowercase SHA-256 of the canonical schema text.</summary>
    internal string HashHex { get; }
}
