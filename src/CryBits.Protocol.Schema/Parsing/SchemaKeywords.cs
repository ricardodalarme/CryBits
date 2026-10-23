using CryBits.Protocol.Schema.Model;
using System;

namespace CryBits.Protocol.Schema.Parsing;

/// <summary>Keyword, primitive, channel, and flag name mappings shared by the parser and canonicalizer.</summary>
internal static class SchemaKeywords
{
    internal static bool IsDeclarationKeyword(string text)
    {
        return string.Equals(text, "enum", StringComparison.Ordinal)
            || string.Equals(text, "struct", StringComparison.Ordinal)
            || string.Equals(text, "message", StringComparison.Ordinal)
            || string.Equals(text, "component", StringComparison.Ordinal)
            || string.Equals(text, "command", StringComparison.Ordinal)
            || string.Equals(text, "event", StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns whether an identifier is a grammar keyword, primitive type name, or
    /// other reserved word that must not be used as a declaration name.
    /// </summary>
    internal static bool IsReservedName(string text)
    {
        if (IsDeclarationKeyword(text))
        {
            return true;
        }

        switch (text)
        {
            case "package":
            case "reserved":
            case "array":
            case "optional":
            case "fixed_string":
            case "content_id":
            case "asset_id":
            case "hash32":
            case "id":
            case "channel":
            case "flags":
            case "control":
            case "commands":
            case "bulk":
            case "snapshots":
            case "replicated":
            case "server_only":
            case "persistent":
            case "true":
            case "false":
                return true;
            default:
                return TryParsePrimitive(text, out _);
        }
    }

    internal static bool TryParsePrimitive(string text, out PrimitiveKind kind)
    {
        switch (text)
        {
            case "u8":
                kind = PrimitiveKind.U8;
                return true;
            case "u16":
                kind = PrimitiveKind.U16;
                return true;
            case "u32":
                kind = PrimitiveKind.U32;
                return true;
            case "u64":
                kind = PrimitiveKind.U64;
                return true;
            case "i8":
                kind = PrimitiveKind.I8;
                return true;
            case "i16":
                kind = PrimitiveKind.I16;
                return true;
            case "i32":
                kind = PrimitiveKind.I32;
                return true;
            case "i64":
                kind = PrimitiveKind.I64;
                return true;
            case "bool":
                kind = PrimitiveKind.Bool;
                return true;
            case "string":
                kind = PrimitiveKind.String;
                return true;
            case "bytes":
                kind = PrimitiveKind.Bytes;
                return true;
            case "uuid":
                kind = PrimitiveKind.Uuid;
                return true;
            case "hash32":
                kind = PrimitiveKind.Hash32;
                return true;
            default:
                kind = PrimitiveKind.U8;
                return false;
        }
    }

    internal static bool TryParseChannel(string text, out ChannelKind channel)
    {
        switch (text)
        {
            case "control":
                channel = ChannelKind.Control;
                return true;
            case "commands":
                channel = ChannelKind.Commands;
                return true;
            case "bulk":
                channel = ChannelKind.Bulk;
                return true;
            case "snapshots":
                channel = ChannelKind.Snapshots;
                return true;
            default:
                channel = ChannelKind.Control;
                return false;
        }
    }

    internal static bool TryParseFlag(string text, out ComponentFlags flag)
    {
        switch (text)
        {
            case "replicated":
                flag = ComponentFlags.Replicated;
                return true;
            case "server_only":
                flag = ComponentFlags.ServerOnly;
                return true;
            case "persistent":
                flag = ComponentFlags.Persistent;
                return true;
            default:
                flag = ComponentFlags.None;
                return false;
        }
    }

    internal static string PrimitiveName(PrimitiveKind kind)
    {
        switch (kind)
        {
            case PrimitiveKind.U8:
                return "u8";
            case PrimitiveKind.U16:
                return "u16";
            case PrimitiveKind.U32:
                return "u32";
            case PrimitiveKind.U64:
                return "u64";
            case PrimitiveKind.I8:
                return "i8";
            case PrimitiveKind.I16:
                return "i16";
            case PrimitiveKind.I32:
                return "i32";
            case PrimitiveKind.I64:
                return "i64";
            case PrimitiveKind.Bool:
                return "bool";
            case PrimitiveKind.String:
                return "string";
            case PrimitiveKind.Bytes:
                return "bytes";
            case PrimitiveKind.Uuid:
                return "uuid";
            case PrimitiveKind.Hash32:
                return "hash32";
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown primitive kind.");
        }
    }

    internal static string ChannelName(ChannelKind channel)
    {
        switch (channel)
        {
            case ChannelKind.Control:
                return "control";
            case ChannelKind.Commands:
                return "commands";
            case ChannelKind.Bulk:
                return "bulk";
            case ChannelKind.Snapshots:
                return "snapshots";
            default:
                throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unknown channel kind.");
        }
    }

    internal static string FlagName(ComponentFlags flag)
    {
        switch (flag)
        {
            case ComponentFlags.Replicated:
                return "replicated";
            case ComponentFlags.ServerOnly:
                return "server_only";
            case ComponentFlags.Persistent:
                return "persistent";
            default:
                throw new ArgumentOutOfRangeException(nameof(flag), flag, "Unknown component flag.");
        }
    }
}
