namespace CryBits.CodeGen.Tests;

/// <summary>Schema sources and generated-code drivers used by the wire generator tests.</summary>
internal static class TestSchemas
{
    /// <summary>Small schema with a checked-in golden generated source.</summary>
    internal const string Golden = """
        package crybits.tests.golden;

        enum Mode {
            Off = 0;
            On = 1;
        }

        message Ping (id = 5, channel = bulk) {
            1: u32 sequence = 0;
            2: optional<fixed_string<16>> label;
        }
        """;

    /// <summary>Small struct-bearing schema with a checked-in golden generated source.</summary>
    internal const string GoldenStruct = """
        package crybits.tests.golden_struct;

        struct Point {
            1: i32 x;
            2: i32 y;
        }

        message Holder (id = 1, channel = control) {
            1: Point point;
            2: array<Point, 2> points;
        }
        """;

    /// <summary>Schema that exercises every supported wire shape.</summary>
    internal const string KitchenSink = """
        package crybits.tests.kitchen_sink;

        enum SmallMode {
            Zero = 0;
            One = 1;
            Two = 2;
        }

        enum WideMode {
            First = 0;
            Second = 40000;
        }

        enum IntMode {
            Low = 0;
            High = 70000;
        }

        message Everything (id = 1, channel = control) {
            1: u8 a_u8;
            2: u16 a_u16;
            3: u32 a_u32;
            4: u64 a_u64;
            5: i8 a_i8;
            6: i16 a_i16;
            7: i32 a_i32;
            8: i64 a_i64;
            9: bool a_bool;
            10: string a_string;
            11: bytes a_bytes;
            12: uuid a_guid;
            13: asset_id an_asset;
            14: content_id<World.Map> a_content;
            15: fixed_string<24> a_fixed;
            16: optional<u32> an_optional;
            17: optional<string> an_optional_string;
            18: optional<string> an_absent_string;
            19: array<u16, 3> an_array;
            20: array<optional<u64>, 2> an_optional_array;
            21: SmallMode a_small;
            22: WideMode a_wide;
            23: IntMode an_int;
            24: optional<array<content_id<World.Item>, 2>> a_nested;
        }

        message TextOnly (id = 2, channel = control) {
            1: string text;
        }

        message FixedOnly (id = 3, channel = control) {
            1: fixed_string<4> text;
        }

        message EnumOnly (id = 4, channel = control) {
            1: SmallMode mode;
        }

        message OptionalOnly (id = 5, channel = control) {
            1: optional<u32> value;
        }

        message Numbers (id = 6, channel = bulk) {
            1: u16 value;
            2: i32 delta;
        }

        message GuidCarrier (id = 7, channel = bulk) {
            1: uuid id;
        }

        message ArrayOnly (id = 8, channel = bulk) {
            1: array<u8, 3> values;
        }
        """;

    /// <summary>Strongly typed driver compiled together with the kitchen-sink output.</summary>
    internal const string KitchenSinkDriver = """
        using System;
        using System.Buffers;
        using CryBits.Networking.Messages;

        namespace CryBits.CodeGen.Tests.Generated;

        public static class KitchenSinkDriver
        {
            public static Everything CreateEverything()
            {
                return new Everything(
                    (byte)200,
                    (ushort)60000,
                    4000000000u,
                    18000000000000000000ul,
                    (sbyte)-100,
                    (short)-30000,
                    -2000000000,
                    -8000000000000000000L,
                    true,
                    "hello \u00e9\u00e8",
                    new byte[] { 1, 2, 3, 4 },
                    new Guid("00112233-4455-6677-8899-aabbccddeeff"),
                    new Guid("ffeeddcc-bbaa-9988-7766-554433221100"),
                    new Guid("01020304-0506-0708-090a-0b0c0d0e0f10"),
                    "fixed text",
                    12345u,
                    "present",
                    null,
                    new ushort[] { 1, 2, 3 },
                    new ulong?[] { 7ul, null },
                    SmallMode.Two,
                    WideMode.Second,
                    IntMode.High,
                    new Guid[] { new Guid("11111111-1111-1111-1111-111111111111"), new Guid("22222222-2222-2222-2222-222222222222") });
            }

            public static byte[] EncodeEverything()
            {
                var writer = new ArrayBufferWriter<byte>();
                CreateEverything().WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeEverything(byte[] payload)
            {
                return Everything.ReadFrom(payload);
            }

            public static object DecodeEverythingRegistry(byte[] payload)
            {
                MessageRegistry.TryRead(MessageIds.Everything, payload, out object? message);
                return message!;
            }

            public static byte[] EncodeEverythingRegistry(object message)
            {
                var writer = new ArrayBufferWriter<byte>();
                MessageRegistry.TryWrite(MessageIds.Everything, message, writer);
                return writer.WrittenSpan.ToArray();
            }

            public static bool RegistryRejectsUnknownId(byte[] payload)
            {
                return MessageRegistry.TryRead(65000, payload, out _);
            }

            public static object DecodeTextOnly(byte[] payload)
            {
                return TextOnly.ReadFrom(payload);
            }

            public static object DecodeFixedOnly(byte[] payload)
            {
                return FixedOnly.ReadFrom(payload);
            }

            public static object DecodeEnumOnly(byte[] payload)
            {
                return EnumOnly.ReadFrom(payload);
            }

            public static object DecodeOptionalOnly(byte[] payload)
            {
                return OptionalOnly.ReadFrom(payload);
            }

            public static byte[] EncodeOptionalOnly(uint? value)
            {
                var writer = new ArrayBufferWriter<byte>();
                new OptionalOnly(value).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeNumbers(byte[] payload)
            {
                return Numbers.ReadFrom(payload);
            }

            public static byte[] EncodeFixedOnly(string text)
            {
                var writer = new ArrayBufferWriter<byte>();
                new FixedOnly(text).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static byte[] EncodeEnumOnly(int raw)
            {
                var writer = new ArrayBufferWriter<byte>();
                new EnumOnly((SmallMode)raw).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static byte[] EncodeArrayOnly(byte[] values)
            {
                var writer = new ArrayBufferWriter<byte>();
                new ArrayOnly(values).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static byte[] EncodeNumbers(ushort value, int delta)
            {
                var writer = new ArrayBufferWriter<byte>();
                new Numbers(value, delta).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static byte[] EncodeGuid(Guid id)
            {
                var writer = new ArrayBufferWriter<byte>();
                new GuidCarrier(id).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }
        }
        """;

    /// <summary>Schema used to prove canonical hashing and stability.</summary>
    internal const string HashSample = """
        package crybits.tests.hash;

        enum Mode {
            Off = 0;
            On = 1;
        }

        message Ping (id = 9, channel = control) {
            1: u16 protocol_major;
            2: optional<string> tag;
        }
        """;

    /// <summary>Schema that exercises struct, hash32, and optional-shape codecs.</summary>
    internal const string Structs = """
        package crybits.tests.structs;

        enum Small {
            A = 0;
            B = 1;
        }

        struct Point {
            1: i32 x;
            2: i32 y;
        }

        struct Inner {
            1: string label;
            2: hash32 id;
        }

        struct Outer {
            1: Inner inner;
            2: u16 version;
        }

        struct Bag {
            1: array<Point, 3> points;
            2: optional<Point> maybe_point;
            3: bytes payload;
            4: fixed_string<8> tag;
            5: optional<Inner> maybe_inner;
        }

        message Holder (id = 1, channel = control) {
            1: Outer outer;
            2: array<Point, 2> points;
            3: optional<Point> maybe_point;
            4: hash32 digest;
        }

        message OptionalShapes (id = 2, channel = control) {
            1: optional<u8> maybe_byte;
            2: optional<uuid> maybe_id;
            3: optional<bool> maybe_flag;
            4: optional<bytes> maybe_bytes;
            5: optional<fixed_string<6>> maybe_text;
            6: optional<Small> maybe_enum;
        }
        """;

    /// <summary>Driver compiled with the struct protocol.</summary>
    internal const string StructDriver = """
        using System;
        using System.Buffers;
        using CryBits.Core.Hashing;
        using CryBits.Networking.Messages;

        namespace CryBits.CodeGen.Tests.Generated;

        public static class StructDriver
        {
            public static ContentHash Digest() => ContentHash.FromUtf8("digest");

            public static ContentHash InnerId() => ContentHash.FromUtf8("inner");

            public static byte[] EncodePoint(int x, int y)
            {
                var writer = new ArrayBufferWriter<byte>();
                new Point(x, y).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodePoint(byte[] payload) => Point.ReadFrom(payload);

            public static byte[] EncodeHolder()
            {
                var inner = new Inner("inner label", InnerId());
                var outer = new Outer(inner, 7);
                var holder = new Holder(
                    outer,
                    new[] { new Point(1, 2), new Point(3, 4) },
                    new Point(5, 6),
                    Digest());
                var writer = new ArrayBufferWriter<byte>();
                holder.WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeHolder(byte[] payload) => Holder.ReadFrom(payload);

            public static byte[] EncodeBag(bool present)
            {
                var bag = new Bag(
                    new[] { new Point(1, 1), new Point(2, 2), new Point(3, 3) },
                    present ? new Point(7, 8) : (Point?)null,
                    new byte[] { 9, 8 },
                    "tag",
                    new Inner("opt", InnerId()));
                var writer = new ArrayBufferWriter<byte>();
                bag.WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeBag(byte[] payload) => Bag.ReadFrom(payload);

            public static byte[] EncodeOptionalShapes()
            {
                var writer = new ArrayBufferWriter<byte>();
                new OptionalShapes(
                    (byte)3,
                    new Guid("00112233-4455-6677-8899-aabbccddeeff"),
                    true,
                    new byte[] { 1, 2 },
                    "ééé",
                    Small.B).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static byte[] EncodeOptionalAbsent()
            {
                var writer = new ArrayBufferWriter<byte>();
                new OptionalShapes(null, null, null, null, null, null).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeOptionalShapes(byte[] payload) => OptionalShapes.ReadFrom(payload);
        }
        """;

    /// <summary>W5-C common schema: version and capability declarations.</summary>
    internal const string HandshakeCommon = """
        package crybits.protocol;

        struct ProtocolVersion {
            1: u16 major;
            2: u16 minor;
        }

        enum ProtocolCapabilities {
            None = 0;
            Zones = 1;
            Chat = 2;
        }
        """;

    /// <summary>W5-C handshake schema.</summary>
    internal const string HandshakeMessages = """
        package crybits.protocol;

        message ClientHello (id = 1, channel = control) {
            1: ProtocolVersion version;
            2: hash32 schema_hash;
            3: string client_version;
            4: uuid content_revision;
            5: u64 capabilities;
        }

        message ServerHello (id = 2, channel = control) {
            1: uuid session_token;
            2: u16 tick_rate;
            3: u16 snapshot_rate;
            4: hash32 content_manifest_hash;
            5: u64 server_tick;
            6: u64 capabilities;
        }

        message ProtocolError (id = 3, channel = control) {
            1: u16 code;
            2: string detail;
        }
        """;

    /// <summary>W5-C auth schema with the by-value character summary.</summary>
    internal const string HandshakeAuth = """
        package crybits.protocol;

        struct CharacterSummary {
            1: uuid character_id;
            2: string name;
            3: uuid class_id;
            4: u16 level;
        }

        message Authenticate (id = 4, channel = control) {
            1: string username;
            2: string password;
            3: uuid client_nonce;
        }

        message AuthResult (id = 5, channel = control) {
            1: uuid account_id;
            2: array<CharacterSummary, 8> characters;
            3: u16 error_code;
        }

        message SelectCharacter (id = 6, channel = control) {
            1: uuid character_id;
        }

        message ContentManifest (id = 7, channel = bulk) {
            1: uuid content_revision;
            2: u32 asset_count;
            3: hash32 manifest_hash;
        }

        message ZoneReady (id = 8, channel = control) {
            1: uuid zone_id;
            2: uuid content_revision;
        }
        """;

    /// <summary>Driver compiled with the W5-C handshake protocol.</summary>
    internal const string HandshakeDriver = """
        using System;
        using System.Buffers;
        using CryBits.Core.Hashing;
        using CryBits.Networking.Messages;

        namespace CryBits.CodeGen.Tests.Generated;

        public static class HandshakeDriver
        {
            public static ContentHash ManifestHash() => ContentHash.FromUtf8("manifest");

            public static byte[] EncodeAuthResult()
            {
                var characters = new CharacterSummary[8];
                for (int i = 0; i < characters.Length; i++)
                {
                    characters[i] = new CharacterSummary(
                        new Guid("0000000" + i + "-1111-2222-3333-444444444444"),
                        "hero" + i,
                        new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
                        (ushort)(10 + i));
                }

                var writer = new ArrayBufferWriter<byte>();
                new AuthResult(
                    new Guid("ffffffff-1111-2222-3333-444444444444"),
                    characters,
                    (ushort)0).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeAuthResult(byte[] payload) => AuthResult.ReadFrom(payload);

            public static byte[] EncodeContentManifest()
            {
                var writer = new ArrayBufferWriter<byte>();
                new ContentManifest(
                    new Guid("12345678-1111-2222-3333-444444444444"),
                    12u,
                    ManifestHash()).WriteTo(writer);
                return writer.WrittenSpan.ToArray();
            }

            public static object DecodeContentManifest(byte[] payload) => ContentManifest.ReadFrom(payload);

            public static string ClientHelloChannel() => MessageChannels.Of(MessageIds.ClientHello)?.ToString() ?? "none";

            public static string ContentManifestChannel() => MessageChannels.Of(MessageIds.ContentManifest)?.ToString() ?? "none";

            public static string UnknownChannel() => MessageChannels.Of(65000)?.ToString() ?? "none";
        }
        """;
}
