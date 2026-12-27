using CryBits.Core.Hashing;

namespace CryBits.Simulation.State;

/// <summary>One saved state as it was last captured.</summary>
/// <param name="Key">The name it is stored under.</param>
/// <param name="Revision">The revision that was written.</param>
/// <param name="Data">What it wrote.</param>
public readonly record struct SavedStateValue(string Key, long Revision, string Data);

/// <summary>
/// Every <see cref="ISavedState"/> of one world. The tick thread captures them after a tick; a saving thread
/// reads the captured text, so it never touches state a tick is changing.
/// </summary>
public sealed class SavedStates
{
    private readonly ISavedState[] _states;
    private SavedStateValue[] _values;

    /// <summary>Collects the states of one world.</summary>
    /// <param name="states">The states, each with its own key.</param>
    /// <exception cref="ArgumentException">Two states share a key.</exception>
    public SavedStates(IEnumerable<ISavedState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        _states = [.. states.OrderBy(static state => state.Key, StringComparer.Ordinal)];
        for (var index = 1; index < _states.Length; index++)
        {
            if (string.Equals(_states[index - 1].Key, _states[index].Key, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Two saved states use the key '{_states[index].Key}'.", nameof(states));
            }
        }

        _values = [.. _states.Select(static state => new SavedStateValue(state.Key, state.Revision, state.Write()))];
        Undoable = [.. _states.OfType<ITickUndo>()];
    }

    /// <summary>The states a cancelled zone tick has to take its writes back from.</summary>
    public IReadOnlyList<ITickUndo> Undoable { get; }

    /// <summary>The states as of the last <see cref="Capture"/>, in key order. Safe to read from any thread.</summary>
    public IReadOnlyList<SavedStateValue> Values => Volatile.Read(ref _values);

    /// <summary>Writes the states that changed. Call it on the tick thread, or while nothing ticks.</summary>
    public void Capture()
    {
        SavedStateValue[]? next = null;
        for (var index = 0; index < _states.Length; index++)
        {
            var state = _states[index];
            if (state.Revision == _values[index].Revision)
            {
                continue;
            }

            next ??= [.. _values];
            next[index] = new SavedStateValue(state.Key, state.Revision, state.Write());
        }

        if (next is not null)
        {
            Volatile.Write(ref _values, next);
        }
    }

    /// <summary>Reads a stored text into the state of that key, before anything ticks.</summary>
    /// <param name="key">The stored name.</param>
    /// <param name="data">The stored text.</param>
    /// <returns><see langword="false"/> when no state has the key or it could not all be read.</returns>
    public bool TryRead(string key, string data)
    {
        for (var index = 0; index < _states.Length; index++)
        {
            if (!string.Equals(_states[index].Key, key, StringComparison.Ordinal))
            {
                continue;
            }

            var read = _states[index].TryRead(data);
            Capture();
            return read;
        }

        return false;
    }

    /// <summary>Appends the captured states to a state hash.</summary>
    /// <param name="hasher">The hash to extend.</param>
    public void AppendTo(ref StateHasher hasher)
    {
        foreach (var value in Volatile.Read(ref _values))
        {
            hasher.Append(value.Key);
            hasher.Append(value.Data);
        }
    }
}
