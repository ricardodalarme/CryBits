using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;

namespace CryBits.Networking.Tests.Security;

public sealed class ConnectTokenTests
{
    private static readonly CanonicalClientAddress IpV4 = CanonicalClientAddress.From(
        System.Net.IPAddress.Parse("192.0.2.10")
    );

    private static readonly CanonicalClientAddress IpV6 = CanonicalClientAddress.From(
        System.Net.IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:dddd")
    );

    [Fact]
    public void Canonical_address_keeps_ipv4_exact_and_masks_ipv6_to_64()
    {
        Assert.Equal(CanonicalClientAddress.IpV4Family, IpV4.Family);
        Assert.Equal("192.0.2.10", IpV4.ToString());
        Assert.Equal(5, IpV4.Size);

        Assert.Equal(CanonicalClientAddress.IpV6Family, IpV6.Family);
        Assert.Equal("2001:db8:1:2::/64", IpV6.ToString());
        Assert.Equal(9, IpV6.Size);

        // Two addresses on one /64 are intentionally the same canonical client.
        var sibling = CanonicalClientAddress.From(System.Net.IPAddress.Parse("2001:db8:1:2:1:2:3:4"));
        Assert.Equal(IpV6, sibling);

        // An IPv4-mapped IPv6 address is IPv4, not IPv6.
        var mapped = CanonicalClientAddress.From(System.Net.IPAddress.Parse("::ffff:192.0.2.10"));
        Assert.Equal(IpV4, mapped);

        // Wire form round-trips family and bytes.
        Span<byte> buffer = stackalloc byte[9];
        var written = IpV6.WriteTo(buffer);
        Assert.Equal(9, written);
        Assert.True(CanonicalClientAddress.TryRead(buffer[..written], out var read));
        Assert.Equal(IpV6, read);
        Assert.False(CanonicalClientAddress.TryRead([3, 1, 2, 3, 4], out _));
        Assert.False(CanonicalClientAddress.TryRead([1, 2, 3], out _));
    }

    [Fact]
    public void Issued_tokens_have_exact_layout_and_open_with_the_same_key()
    {
        var random = new CountingRandomSource(0x11);
        var ring = new ConnectTokenKeyRing(random);
        var issuer = new ConnectTokenIssuer(ring, random);
        var issuedAt = 1_700_000_000_000;
        var accountId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

        using var issued = issuer.Issue(accountId, 42, IpV4, issuedAt);

        Assert.Equal(ConnectTokenCodec.IpV4TokenSize, issued.Token.Length);
        Assert.Equal(147, issued.Token.Length);
        Assert.Equal((ulong)(issuedAt + 60_000), issued.ExpiresAtUtcMs);
        Assert.True(ConnectTokenCodec.TryParseHeader(issued.Token.Span, out var header));
        Assert.Equal((byte)1, header.KeyId);
        Assert.Equal(issued.ExpiresAtUtcMs, header.ExpiresAtUtcMs);
        Assert.Equal(issued.TokenId, header.TokenId);

        Span<byte> key = stackalloc byte[32];
        Assert.True(ring.TryResolve(header.KeyId, 0, key));
        Assert.True(ConnectTokenCodec.TryOpen(issued.Token.Span, key, out var contents));
        Assert.NotNull(contents);
        using (contents)
        {
            Assert.Equal(accountId, contents!.AccountId);
            Assert.Equal(42, contents.CredentialVersion);
            Assert.Equal(IpV4, contents.BoundClientAddress);
            Assert.Equal(issued.ClientToServerRootKey.ToArray(), contents.ClientToServerRootKey.ToArray());
            Assert.Equal(issued.ServerToClientRootKey.ToArray(), contents.ServerToClientRootKey.ToArray());
            Assert.DoesNotContain("00112233", contents.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // Independent layout check: decrypt with explicitly derived key and read fields in order.
        var token = issued.Token.Span;
        var nonce = token.Slice(10, 12).ToArray();
        var tokenId = token.Slice(22, 16).ToArray();
        byte[] salt = [.. nonce, .. tokenId];
        var derived = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            key.ToArray(),
            32,
            salt,
            Encoding.ASCII.GetBytes("CryBits/1/token-encrypt")
        );
        byte[] aad = [.. Encoding.ASCII.GetBytes("CryBits/1/connect-token"), .. token[..38]];
        var plaintext = new byte[93];
        using (var aes = new AesGcm(derived, 16))
        {
            aes.Decrypt(nonce, token[38..131], token[131..147], plaintext, aad);
        }

        Assert.Equal(accountId.ToByteArray(), plaintext[..16]);
        Assert.Equal(42L, BinaryPrimitives.ReadInt64LittleEndian(plaintext[16..]));
        Assert.Equal((byte)1, plaintext[24]);
        Assert.Equal(IPAddressBytes("192.0.2.10"), plaintext[25..29]);
        Assert.Equal(issued.ClientToServerRootKey.ToArray(), plaintext[29..61]);
        Assert.Equal(issued.ServerToClientRootKey.ToArray(), plaintext[61..93]);

        // A fixed golden digest of the deterministic token freezes version, header and field order.
        Assert.Equal(
            "2b5f615729c455ca9063ef3a6470c72b39f2f8068553847e471c8b90cde570d8",
            Convert.ToHexString(SHA256.HashData(issued.Token.ToArray())).ToLowerInvariant()
        );
    }

    [Fact]
    public void Ipv6_tokens_are_151_bytes_and_carry_the_64_bit_prefix()
    {
        var random = new CountingRandomSource(0x21);
        var ring = new ConnectTokenKeyRing(random);
        var issuer = new ConnectTokenIssuer(ring, random);
        using var issued = issuer.Issue(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), 7, IpV6, 1000);

        Assert.Equal(151, issued.Token.Length);
        Span<byte> key = stackalloc byte[32];
        Assert.True(ring.TryResolve(1, 0, key));
        Assert.True(ConnectTokenCodec.TryOpen(issued.Token.Span, key, out var contents));
        using (contents)
        {
            Assert.Equal(IpV6, contents!.BoundClientAddress);
            Assert.Equal(7, contents.CredentialVersion);
        }
    }

    [Theory]
    [InlineData(146)]
    [InlineData(148)]
    [InlineData(150)]
    [InlineData(152)]
    [InlineData(0)]
    public void Wrong_token_lengths_are_refused_before_decryption(int length)
    {
        var token = new byte[length];
        if (length > 0)
        {
            token[0] = 1;
        }

        if (length > 1)
        {
            token[1] = 1;
        }

        if (length > 2)
        {
            token[2] = 1;
        }

        Assert.False(ConnectTokenCodec.TryParseHeader(token, out _));
        Assert.False(ConnectTokenCodec.TryOpen(token, new byte[32], out _));
    }

    [Fact]
    public void Altered_header_or_ciphertext_or_wrong_key_is_refused()
    {
        var random = new CountingRandomSource(0x31);
        var ring = new ConnectTokenKeyRing(random);
        var issuer = new ConnectTokenIssuer(ring, random);
        using var issued = issuer.Issue(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), 1, IpV4, 10);
        Span<byte> key = stackalloc byte[32];
        Assert.True(ring.TryResolve(1, 0, key));

        foreach (var offset in new[] { 1, 2, 10, 22, 38, 100, 146 })
        {
            var altered = issued.Token.ToArray();
            altered[offset] ^= 0x01;
            Assert.False(ConnectTokenCodec.TryOpen(altered, key, out _), $"offset {offset}");
        }

        var wrongKey = key.ToArray();
        wrongKey[0] ^= 0x80;
        Assert.False(ConnectTokenCodec.TryOpen(issued.Token.Span, wrongKey, out _));
    }

    [Fact]
    public void Contents_dispose_zeroes_root_keys()
    {
        var random = new CountingRandomSource(0x41);
        var ring = new ConnectTokenKeyRing(random);
        var issuer = new ConnectTokenIssuer(ring, random);
        using var issued = issuer.Issue(Guid.NewGuid(), 1, IpV4, 10);
        Span<byte> key = stackalloc byte[32];
        Assert.True(ring.TryResolve(1, 0, key));
        Assert.True(ConnectTokenCodec.TryOpen(issued.Token.Span, key, out var contents));
        Assert.NotNull(contents);
        contents!.Dispose();

        Assert.Throws<ObjectDisposedException>(() => _ = contents.ClientToServerRootKey);
        Assert.Equal(nameof(ConnectTokenContents), contents.ToString());
        Assert.Equal(nameof(IssuedConnectToken), issued.ToString());
    }

    [Fact]
    public void Token_key_ring_restart_uses_a_fresh_key_and_refuses_old_tokens()
    {
        var firstRing = new ConnectTokenKeyRing(new CountingRandomSource(0x05));
        var secondRing = new ConnectTokenKeyRing(new CountingRandomSource(0x90));

        Span<byte> firstKey = stackalloc byte[32];
        Span<byte> secondKey = stackalloc byte[32];
        Assert.True(firstRing.TryResolve(1, 0, firstKey));
        Assert.True(secondRing.TryResolve(1, 0, secondKey));
        Assert.False(firstKey.SequenceEqual(secondKey));

        // A token issued before a restart fails decryption under the new process key.
        var random = new CountingRandomSource(0x44);
        var issuer = new ConnectTokenIssuer(firstRing, random);
        using var issued = issuer.Issue(Guid.NewGuid(), 1, IpV4, 10);
        Assert.True(ConnectTokenCodec.TryOpen(issued.Token.Span, firstKey, out _));
        Assert.False(ConnectTokenCodec.TryOpen(issued.Token.Span, secondKey, out _));
        firstRing.Dispose();
        secondRing.Dispose();
    }

    [Fact]
    public void Rotation_retains_the_previous_key_only_for_the_lifetime_and_second_rotation_drops_it()
    {
        long now = 1_000;
        var ring = new ConnectTokenKeyRing(new CountingRandomSource(0x01));
        Span<byte> first = stackalloc byte[32];
        Assert.True(ring.TryCopyCurrent(out var firstId, first));
        Assert.Equal((byte)1, firstId);

        var secondId = ring.Rotate(now);
        Assert.Equal((byte)2, secondId);
        Assert.True(ring.HasRetainedPreviousKey(now));
        Assert.True(ring.TryResolve(1, now + 59_999, first));
        Assert.False(ring.TryResolve(1, now + 60_000, first));

        // Second rotation before the previous retention expires drops the older key at once.
        var thirdId = ring.Rotate(now + 1_000);
        Assert.Equal((byte)3, thirdId);
        Assert.False(ring.TryResolve(1, now + 1_000, first));
        Assert.True(ring.TryResolve(2, now + 1_000, first));

        ring.Dispose();
        Assert.False(ring.TryResolve(3, 0, first));
    }

    [Fact]
    public void A_backwards_timestamp_drops_the_previous_key_and_cannot_extend_it()
    {
        var ring = new ConnectTokenKeyRing(new CountingRandomSource(0x01));
        Span<byte> first = stackalloc byte[32];
        Assert.True(ring.TryCopyCurrent(out _, first));
        ring.Rotate(1_000);

        // A caller clock earlier than the rotation fails closed instead of keeping the old key alive.
        Assert.False(ring.TryResolve(1, 999, first));
        Assert.False(ring.HasRetainedPreviousKey(999));
        Assert.True(ring.TryResolve(2, 999, first));
        ring.Dispose();
    }

    [Fact]
    public void Token_key_schedule_derives_four_distinct_keys_with_fixed_labels()
    {
        byte[] rootC2s = [.. Enumerable.Range(1, 32).Select(static i => (byte)i)];
        byte[] rootS2c = [.. Enumerable.Range(33, 32).Select(static i => (byte)i)];
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] nonce = [9, 10, 11, 12, 13, 14, 15, 16];
        var hC2s = new byte[32];
        var hS2c = new byte[32];
        var pC2s = new byte[32];
        var pS2c = new byte[32];

        TokenKeySchedule.DeriveConnectionKeys(rootC2s, rootS2c, salt, nonce, hC2s, hS2c, pC2s, pS2c);

        Assert.Equal(4, new[] { hC2s, hS2c, pC2s, pS2c }.Select(Convert.ToHexString).Distinct().Count());

        // Independent derivation: salt is clientSalt || serverNonce in that exact order.
        byte[] independentSalt = [.. salt, .. nonce];
        var expectedHC2s = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            rootC2s,
            32,
            independentSalt,
            Encoding.ASCII.GetBytes("CryBits/1/handshake-c2s")
        );
        var expectedS2c = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            rootS2c,
            32,
            independentSalt,
            Encoding.ASCII.GetBytes("CryBits/1/packet-s2c")
        );
        Assert.Equal(expectedHC2s, hC2s);
        Assert.Equal(expectedS2c, pS2c);

        byte[] swappedSalt = [.. nonce, .. salt];
        var swapped = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            rootC2s,
            32,
            swappedSalt,
            Encoding.ASCII.GetBytes("CryBits/1/handshake-c2s")
        );
        Assert.NotEqual(hC2s, swapped);

        Assert.Equal(
            "8ef05a09e8100b1370e5811339b3ca75d5c066a63fb2006bbd45e04adcb4bc14",
            Convert.ToHexString(hC2s).ToLowerInvariant()
        );
    }

    private static byte[] IPAddressBytes(string address) => System.Net.IPAddress.Parse(address).GetAddressBytes();
}
