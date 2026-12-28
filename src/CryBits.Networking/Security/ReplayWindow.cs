namespace CryBits.Networking.Security;

/// <summary>
/// The 512-frame per-direction replay window.
/// </summary>
/// <remarks>
/// <para>
/// The window tracks a 64-bit highest accepted sequence and a 512-bit received bitmap. A sequence is
/// acceptable when it is not <see cref="ulong.MaxValue"/>, has not already been accepted, and is inside
/// the window (or newer than the highest). The subtraction check is unsigned-overflow safe.
/// </para>
/// <para>
/// A caller checks <see cref="CanAccept"/> before decrypting and calls <see cref="Commit"/> only after
/// the tag verifies, so a failed authentication never advances the window.
/// </para>
/// </remarks>
public sealed class ReplayWindow
{
    /// <summary>The number of sequence positions the window covers.</summary>
    public const int WindowSize = 512;

    private const int WordCount = WindowSize / 64;

    private readonly ulong[] _received = new ulong[WordCount];

    /// <summary>The highest accepted sequence, or zero before the first acceptance.</summary>
    public ulong Highest { get; private set; }

    /// <summary>Whether any sequence was accepted yet.</summary>
    public bool HasHighest { get; private set; }

    /// <summary>Returns whether <paramref name="sequence"/> may be accepted now.</summary>
    /// <param name="sequence">The candidate sequence.</param>
    /// <returns><see langword="true"/> when it is fresh and inside the window.</returns>
    public bool CanAccept(ulong sequence)
    {
        if (sequence == ulong.MaxValue)
        {
            return false;
        }

        if (!HasHighest || sequence > Highest)
        {
            return true;
        }

        var difference = Highest - sequence;
        if (difference >= WindowSize)
        {
            return false;
        }

        return (_received[difference >> 6] & (1UL << (int)(difference & 63))) == 0;
    }

    /// <summary>Records an accepted sequence and advances the window.</summary>
    /// <param name="sequence">The accepted sequence.</param>
    /// <returns><see langword="true"/> when the sequence was acceptable and is now marked.</returns>
    public bool Commit(ulong sequence)
    {
        if (!CanAccept(sequence))
        {
            return false;
        }

        if (!HasHighest)
        {
            HasHighest = true;
            Highest = sequence;
            Array.Clear(_received);
            _received[0] = 1;
            return true;
        }

        if (sequence > Highest)
        {
            var advance = sequence - Highest;
            if (advance >= WindowSize)
            {
                Array.Clear(_received);
            }
            else
            {
                ShiftLeft((int)advance);
            }

            Highest = sequence;
            _received[0] |= 1UL;
            return true;
        }

        var difference = Highest - sequence;
        _received[difference >> 6] |= 1UL << (int)(difference & 63);
        return true;
    }

    /// <summary>Forgets every accepted sequence.</summary>
    public void Reset()
    {
        Array.Clear(_received);
        Highest = 0;
        HasHighest = false;
    }

    private void ShiftLeft(int bits)
    {
        var wordShift = bits >> 6;
        var bitShift = bits & 63;
        Span<ulong> shifted = stackalloc ulong[WordCount];

        for (var word = WordCount - 1; word >= 0; word--)
        {
            var source = word - wordShift;
            ulong value = 0;
            if (source >= 0)
            {
                value = _received[source] << bitShift;
                if (bitShift != 0 && source - 1 >= 0)
                {
                    value |= _received[source - 1] >> (64 - bitShift);
                }
            }

            shifted[word] = value;
        }

        shifted.CopyTo(_received);
    }
}
