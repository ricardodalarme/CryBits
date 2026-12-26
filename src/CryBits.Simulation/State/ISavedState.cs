namespace CryBits.Simulation.State;

/// <summary>
/// State that belongs to no entity, such as parties or world variables. Saving, the state hash and a replay
/// all read it through this one contract, so a feature implements it once.
/// </summary>
/// <remarks>Every member is called on the thread that ticks the world, or before it starts.</remarks>
public interface ISavedState
{
    /// <summary>The name the state is stored under. It never changes, or saved games lose it.</summary>
    string Key { get; }

    /// <summary>A number that changes whenever <see cref="Write"/> would return something else.</summary>
    long Revision { get; }

    /// <summary>Writes the state. The same state always writes the same text.</summary>
    string Write();

    /// <summary>Replaces the state with a written one.</summary>
    /// <param name="data">Text that <see cref="Write"/> returned.</param>
    /// <returns>
    /// <see langword="false"/> when not all of it could be read. The host then keeps the stored text as it is.
    /// </returns>
    bool TryRead(string data);
}
