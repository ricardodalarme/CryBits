namespace CryBits.Networking.Tests.Schema;

/// <summary>Shared schema source samples used by the schema toolchain tests.</summary>
internal static class SchemaSamples
{
    /// <summary>A valid schema that exercises every declaration kind and type reference.</summary>
    internal const string Full = """
        // Full protocol schema used by parser and validator tests.
        package crybits.net.protocol;

        /* Channel enumeration. */
        enum ChatChannel {
            Local = 0;
            Global = 1;
            Trade = 2;
        }

        component Transform(id = 1, flags = replicated | persistent) {
            1: i32 x;
            2: i32 y;
            3: optional<fixed_string<32>> label;
            reserved 40-50;
        }

        message MoveRequest(id = 1, channel = commands) {
            1: u8 direction;
            2: u32 sequence = 0;
            3: array<u32, 4> path;
            4: ChatChannel channel = 1;
            reserved 10-12, 20;
        }

        message MoveReply(id = 2, channel = control) {
            1: bool accepted = true;
            2: optional<content_id<World.Map>> map;
            3: asset_id sprite;
            4: bytes payload;
            5: uuid request;
            6: array<content_id<World.Item>, 8> items;
            reserved 100-200;
        }

        command Say(id = 10) {
            1: string text;
            2: ChatChannel channel;
        }

        event Said(id = 11) {
            1: u64 speaker;
            2: string text;
        }

        message Nested(id = 3) {
            1: optional<array<optional<u64>, 3>> tricky;
        }
        """;

    /// <summary>First ordering of a schema used to prove canonicalization is order independent.</summary>
    internal const string OrderedA = """
        package sample.protocol;

        enum Mode {
            Off = 0;
            On = 1;
        }

        component Tint(id = 2, flags = server_only | persistent) {
            1: u8 red;
            2: u8 green;
            3: Mode mode;
            reserved 9-12, 20;
        }

        message Ping(id = 5, channel = bulk) {
            1: u32 sequence = 0;
            2: optional<fixed_string<16>> label;
            reserved 30;
        }

        command Reset(id = 6) {
            1: bool full = false;
        }

        event Pong(id = 7) {
            1: u64 stamp;
        }
        """;

    /// <summary>Same semantic schema as <see cref="OrderedA"/> with shuffled members, fields, and comments.</summary>
    internal const string OrderedB = """
        /* Shuffled on purpose. */
        package sample.protocol;

        event Pong(id = 7) {
            1: u64 stamp;
        }

        // components after events
        component Tint(id = 2, flags = persistent | server_only) {
            reserved 20, 9-12;
            3: Mode mode;
            2: u8 green;
            1: u8 red;
        }

        command Reset(id = 6) {
            1: bool full = false;
        }

        message Ping(id = 5, channel = bulk) {
            reserved 30;
            2: optional<fixed_string<16>> label;
            1: u32 sequence = 0;
        }

        enum Mode {
            On = 1;
            Off = 0;
        }
        """;
}
