using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Channels;

/// <summary>
/// The fragments received so far for one message.
/// </summary>
/// <remarks>
/// A message is assembled once, when its last fragment arrives. The owning buffer bounds how many
/// assemblies exist at once and how many bytes they hold, and prunes unreliable partial messages whose
/// sequence has fallen outside the receive window, so a lossy channel cannot accumulate them without
/// bound.
/// </remarks>
internal sealed class FragmentAssembly
{
    private readonly byte[] _buffer;
    private readonly bool[] _received;
    private int _count;

    /// <summary>Creates an assembly for a message of <paramref name="totalLength"/> bytes.</summary>
    /// <param name="fragmentCount">The number of fragments the message was split into.</param>
    /// <param name="totalLength">The total payload length.</param>
    /// <param name="delivery">The delivery guarantee of the message being assembled.</param>
    public FragmentAssembly(int fragmentCount, int totalLength, DeliveryMode delivery)
    {
        _buffer = new byte[totalLength];
        _received = new bool[fragmentCount];
        FragmentCount = fragmentCount;
        TotalLength = totalLength;
        Delivery = delivery;
    }

    /// <summary>The number of fragments the message was split into.</summary>
    public int FragmentCount { get; }

    /// <summary>The total payload length of the message.</summary>
    public int TotalLength { get; }

    /// <summary>The delivery guarantee of the message.</summary>
    public DeliveryMode Delivery { get; }

    /// <summary>Returns <see langword="true"/> when every fragment has arrived.</summary>
    public bool IsComplete => _count == _received.Length;

    /// <summary>Returns <see langword="true"/> when a fragment describes the same message as this assembly.</summary>
    /// <param name="fragmentCount">The fragment count reported by the arriving fragment.</param>
    /// <param name="totalLength">The total length reported by the arriving fragment.</param>
    /// <returns><see langword="true"/> when the metadata agrees with the first fragment.</returns>
    public bool Matches(int fragmentCount, int totalLength) =>
        fragmentCount == FragmentCount && totalLength == TotalLength;

    /// <summary>Copies one fragment into the message buffer.</summary>
    /// <param name="fragment">The received fragment. Its metadata is validated by the owning buffer.</param>
    public void Add(in InboundFragment fragment)
    {
        if (fragment.FragmentIndex < 0 || fragment.FragmentIndex >= _received.Length)
        {
            return;
        }

        if (fragment.Offset + fragment.Length > _buffer.Length || fragment.Length < 0)
        {
            return;
        }

        if (!_received[fragment.FragmentIndex])
        {
            _received[fragment.FragmentIndex] = true;
            _count++;
        }

        fragment.Payload.AsSpan(fragment.Offset, fragment.Length).CopyTo(_buffer.AsSpan(fragment.Offset));
    }

    /// <summary>Returns the assembled message.</summary>
    /// <returns>The complete payload bytes.</returns>
    public byte[] Assemble() => _buffer;
}
