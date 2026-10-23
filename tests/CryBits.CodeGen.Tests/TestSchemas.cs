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
        using CryBits.Protocol.Messages;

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
}
