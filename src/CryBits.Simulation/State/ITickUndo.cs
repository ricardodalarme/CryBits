namespace CryBits.Simulation.State;

/// <summary>
/// State that every zone shares and a zone tick writes, such as parties and world variables. A cancelled
/// tick discards its zone, so this is what takes the writes it made outside the zone back.
/// </summary>
/// <remarks>Both members are called on the thread that ticks the world.</remarks>
public interface ITickUndo
{
    /// <summary>Remembers the state as it is now. A zone tick is about to run.</summary>
    void Mark();

    /// <summary>Takes back every write made since the last <see cref="Mark"/>.</summary>
    void Undo();
}
