
namespace CryBits.Client.Session;

/// <summary>The last movement inputs, sent again until the server acknowledges them.</summary>
internal sealed class MoveInputHistory
{

    private const int MaxRedundantMoveInputs = 4;

    private readonly List<(uint Sequence, byte[] Frame)> _recentMoveFrames = [];

    private uint _lastMoveAckSequence;

    private static bool IsNewerSequence(uint candidate, uint reference) =>
        unchecked((int)(candidate - reference)) > 0;

    /// <summary>Keeps one input and returns every unacknowledged one, oldest first, as one packet.</summary>
    public byte[] Add(uint sequence, byte[] frame)
    {
        _recentMoveFrames.Add((sequence, frame));
        _recentMoveFrames.RemoveAll(entry => !IsNewerSequence(entry.Sequence, _lastMoveAckSequence));
        while (_recentMoveFrames.Count > MaxRedundantMoveInputs)
        {
            _recentMoveFrames.RemoveAt(0);
        }

        int total = 0;
        for (var index = 0; index < _recentMoveFrames.Count; index++)
        {
            total += _recentMoveFrames[index].Frame.Length;
        }

        var bundle = new byte[total];
        int offset = 0;
        for (var index = 0; index < _recentMoveFrames.Count; index++)
        {
            byte[] copy = _recentMoveFrames[index].Frame;
            copy.CopyTo(bundle, offset);
            offset += copy.Length;
        }

        return bundle;
    }

    /// <summary>Forgets an input that could not be sent.</summary>
    public void Remove(uint sequence) => _recentMoveFrames.RemoveAll(entry => entry.Sequence == sequence);

    /// <summary>Drops the inputs the server has applied.</summary>
    public void Acknowledge(uint sequence)
    {
        if (sequence != 0
            && (_lastMoveAckSequence == 0 || IsNewerSequence(sequence, _lastMoveAckSequence)))
        {
            _lastMoveAckSequence = sequence;
            _recentMoveFrames.RemoveAll(entry => !IsNewerSequence(entry.Sequence, _lastMoveAckSequence));
        }
    }

    public void Clear()
    {
        _recentMoveFrames.Clear();
        _lastMoveAckSequence = 0;
    }
}
