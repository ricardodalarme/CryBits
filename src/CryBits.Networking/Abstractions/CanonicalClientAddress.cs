using System.Net;
using System.Net.Sockets;

namespace CryBits.Networking.Abstractions;

/// <summary>
/// The address family and network prefix a connect token is bound to.
/// </summary>
/// <remarks>
/// <para>
/// One value is used for token binding, per-IP login limits and pending-handshake caps, so all three see
/// the same client. IPv4 stays exact, an IPv4-mapped IPv6 address becomes IPv4, and a native IPv6 address
/// is masked to its <c>/64</c> prefix with the host bits cleared.
/// </para>
/// <para>
/// The on-wire form is a one-byte family (<c>1</c> for IPv4, <c>2</c> for IPv6 <c>/64</c>) followed by
/// four or eight address bytes in network order.
/// </para>
/// </remarks>
public readonly record struct CanonicalClientAddress
{
    /// <summary>The IPv4 family byte.</summary>
    public const byte IpV4Family = 1;

    /// <summary>The IPv6 <c>/64</c> family byte.</summary>
    public const byte IpV6Family = 2;

    /// <summary>The encoded size of an IPv4 address: one family byte and four address bytes.</summary>
    public const int IpV4Size = 5;

    /// <summary>The encoded size of an IPv6 <c>/64</c> address: one family byte and eight address bytes.</summary>
    public const int IpV6Size = 9;

    private CanonicalClientAddress(byte family, ulong prefix)
    {
        Family = family;
        Prefix = prefix;
    }

    /// <summary>The family byte: <see cref="IpV4Family"/> or <see cref="IpV6Family"/>.</summary>
    public byte Family { get; }

    /// <summary>The network-order address bytes as the low 32 or 64 bits of an unsigned integer.</summary>
    public ulong Prefix { get; }

    /// <summary>The encoded size in bytes.</summary>
    public int Size => Family == IpV4Family ? IpV4Size : IpV6Size;

    /// <summary>Normalizes an address so IPv4-mapped IPv6 never bypasses an IPv4 rule.</summary>
    /// <param name="address">The peer address to normalize.</param>
    /// <returns>The canonical address.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> is <see langword="null"/>.</exception>
    public static CanonicalClientAddress From(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> bytes = stackalloc byte[4];
            if (!address.TryWriteBytes(bytes, out var written) || written != 4)
            {
                throw new ArgumentException("The IPv4 address could not be encoded.", nameof(address));
            }

            var value = ((ulong)bytes[0] << 24) | ((ulong)bytes[1] << 16) | ((ulong)bytes[2] << 8) | bytes[3];
            return new CanonicalClientAddress(IpV4Family, value);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            Span<byte> bytes = stackalloc byte[16];
            if (!address.TryWriteBytes(bytes, out var written) || written != 16)
            {
                throw new ArgumentException("The IPv6 address could not be encoded.", nameof(address));
            }

            ulong value = 0;
            for (var index = 0; index < 8; index++)
            {
                value = (value << 8) | bytes[index];
            }

            return new CanonicalClientAddress(IpV6Family, value);
        }

        throw new ArgumentException("Only IP addresses can be bound to a token.", nameof(address));
    }

    /// <summary>Parses a textual address, such as a listener's remote address without a port.</summary>
    /// <param name="text">The address text.</param>
    /// <param name="address">The canonical address when parsing succeeds.</param>
    /// <returns><see langword="true"/> when the text is an IP address.</returns>
    public static bool TryParse(string? text, out CanonicalClientAddress address)
    {
        if (text is null)
        {
            address = default;
            return false;
        }

        // Strip an optional "[v6]:port" or "v4:port" suffix and IPv6 brackets.
        var span = text.AsSpan().Trim();
        if (span.Length >= 2 && span[0] == '[')
        {
            var close = span.IndexOf(']');
            if (close > 0)
            {
                span = span[1..close];
            }
        }
        else if (span.Count(':') == 1 && !IPAddress.TryParse(span, out _))
        {
            var colon = span.LastIndexOf(':');
            if (colon > 0)
            {
                span = span[..colon];
            }
        }

        if (IPAddress.TryParse(span, out var parsed))
        {
            address = From(parsed);
            return true;
        }

        address = default;
        return false;
    }

    /// <summary>Reads the canonical address from its wire form.</summary>
    /// <param name="source">The encoded bytes.</param>
    /// <param name="address">The address when decoding succeeds.</param>
    /// <returns><see langword="true"/> when the bytes are a valid canonical address.</returns>
    public static bool TryRead(ReadOnlySpan<byte> source, out CanonicalClientAddress address)
    {
        address = default;
        if (source.Length < 1)
        {
            return false;
        }

        if (source[0] == IpV4Family)
        {
            if (source.Length != IpV4Size)
            {
                return false;
            }

            var value = ((ulong)source[1] << 24) | ((ulong)source[2] << 16) | ((ulong)source[3] << 8) | source[4];
            address = new CanonicalClientAddress(IpV4Family, value);
            return true;
        }

        if (source[0] == IpV6Family)
        {
            if (source.Length != IpV6Size)
            {
                return false;
            }

            ulong value = 0;
            for (var index = 1; index < IpV6Size; index++)
            {
                value = (value << 8) | source[index];
            }

            address = new CanonicalClientAddress(IpV6Family, value);
            return true;
        }

        return false;
    }

    /// <summary>Writes the canonical wire form into <paramref name="destination"/>.</summary>
    /// <param name="destination">The buffer; it must hold at least <see cref="Size"/> bytes.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public int WriteTo(Span<byte> destination)
    {
        if (destination.Length < Size)
        {
            throw new ArgumentException("The destination is too small for a canonical address.", nameof(destination));
        }

        destination[0] = Family;
        if (Family == IpV4Family)
        {
            destination[1] = (byte)(Prefix >> 24);
            destination[2] = (byte)(Prefix >> 16);
            destination[3] = (byte)(Prefix >> 8);
            destination[4] = (byte)Prefix;
        }
        else
        {
            for (var index = 0; index < 8; index++)
            {
                destination[8 - index] = (byte)(Prefix >> (index * 8));
            }
        }

        return Size;
    }

    /// <summary>The address as text; an IPv6 key carries its <c>/64</c> suffix.</summary>
    /// <returns>The printable address.</returns>
    public override string ToString()
    {
        if (Family == IpV4Family)
        {
            return new IPAddress([
                (byte)(Prefix >> 24),
                (byte)(Prefix >> 16),
                (byte)(Prefix >> 8),
                (byte)Prefix,
            ]).ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        for (var index = 0; index < 8; index++)
        {
            bytes[7 - index] = (byte)(Prefix >> (index * 8));
        }

        return new IPAddress(bytes) + "/64";
    }

    /// <summary>A stable key for limiter dictionaries.</summary>
    /// <returns>The canonical text.</returns>
    public string ToKey() => ToString();

    /// <summary>Canonicalizes an address string for limit keys, or returns it unchanged when it is not an IP.</summary>
    /// <param name="address">The peer address text, or <see langword="null"/>.</param>
    /// <returns>The canonical key, or <paramref name="address"/> when it is not a parseable address.</returns>
    public static string? KeyOf(string? address) => TryParse(address, out var canonical) ? canonical.ToKey() : address;
}
