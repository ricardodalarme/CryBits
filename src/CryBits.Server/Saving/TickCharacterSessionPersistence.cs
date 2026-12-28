using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts.Characters;

namespace CryBits.Server.Saving;

/// <summary>
/// Adapts a drained session snapshot to the tick persistence boundary.
/// </summary>
/// <remarks>
/// <para>
/// A drain does not pass through the simulation's persistence phase, so routing it straight to the worker
/// would skip the played-time accumulator the tick path maintains. This adapter goes through
/// <see cref="TickCharacterPersistence.RequestSave(SessionCharacter, CharacterSavePriority)"/> instead: the
/// record, its played time, and its priority are all decided by the same boundary as a periodic save.
/// </para>
/// <para>
/// It enqueues only. The worker's shutdown flush is what waits for storage, and the runtime inspects its
/// result; a drain never blocks on a database write.
/// </para>
/// </remarks>
public sealed class TickCharacterSessionPersistence : ICharacterSessionPersistence
{
    private readonly TickCharacterPersistence _persistence;

    /// <summary>Creates the adapter.</summary>
    /// <param name="persistence">The tick persistence boundary.</param>
    /// <exception cref="ArgumentNullException"><paramref name="persistence"/> is <see langword="null"/>.</exception>
    public TickCharacterSessionPersistence(TickCharacterPersistence persistence)
    {
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
    }

    /// <inheritdoc />
    public ValueTask<Result> EnqueueAsync(SessionCharacter snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        if (_persistence.RequestSave(snapshot, CharacterSavePriority.Disconnect))
        {
            return ValueTask.FromResult(Result.Ok());
        }

        return ValueTask.FromResult(
            Result.Fail(
                PersistenceErrors.UnavailableError(
                    "The character persistence boundary refused the disconnect snapshot."
                )
            )
        );
    }
}
