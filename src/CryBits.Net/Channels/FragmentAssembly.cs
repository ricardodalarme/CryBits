namespace CryBits.Net.Channels;

/// <summary>
/// The fragments received so far for one message.
/// </summary>
/// <remarks>
/// A message is assembled once, when its last fragment arrives. Partial messages left behind by a
/// dropped fragment are pruned by the owning buffer, so a lossy unreliable channel cannot accumulate
/// them without bound.
/// </remarks>
internal sealed class FragmentAssembly
{
    private readonly byte[] _buffer;
    private readonly bool[] _received;
    private int _count;

    /// <summary>Creates an assembly for a message of <paramref name="totalLength"/> bytes.</summary>
    /// <param name="fragmentCount">The number of fragments the message was split into.</param>
    /// <param name="totalLength">The total payload length.</param>
    public FragmentAssembly(int fragmentCount, int totalLength)
    {
        _buffer = new byte[totalLength];
        _received = new bool[fragmentCount];
        FragmentCount = fragmentCount;
    }

    /// <summary>The number of fragments the message was split into.</summary>
    public int FragmentCount { get; }

    /// <summary>Returns <see langword="true"/> when every fragment has arrived.</summary>
    public bool IsComplete => _count == _received.Length;

    /// <summary>Copies one fragment into the message buffer.</summary>
    /// <param name="fragment">The received fragment.</param>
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
