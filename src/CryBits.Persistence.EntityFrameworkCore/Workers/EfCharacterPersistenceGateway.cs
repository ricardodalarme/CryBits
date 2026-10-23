using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Repositories;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The EF Core gateway for the character persistence worker.
/// </summary>
/// <remarks>
/// Every operation opens and disposes its own store, so a save never shares a context with another
/// character and a debounce window never holds a database connection.
/// </remarks>
public sealed class EfCharacterPersistenceGateway : ICharacterPersistenceGateway
{
    private readonly Func<EfPersistenceStore> _storeFactory;

    /// <summary>Creates the gateway over a store factory.</summary>
    /// <param name="storeFactory">Creates a new, caller-owned store for one operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="storeFactory"/> is <see langword="null"/>.</exception>
    public EfCharacterPersistenceGateway(Func<EfPersistenceStore> storeFactory)
    {
        ArgumentNullException.ThrowIfNull(storeFactory);
        _storeFactory = storeFactory;
    }

    /// <summary>Creates the gateway for a provider and connection string.</summary>
    /// <param name="provider">The provider to use.</param>
    /// <param name="connectionString">The provider connection string.</param>
    /// <returns>A gateway that opens one store per operation.</returns>
    public static EfCharacterPersistenceGateway For(
        PersistenceProvider provider,
        string connectionString) =>
        new(() => EfPersistenceStore.Create(provider, connectionString));

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> LoadAsync(
        Guid characterId,
        CancellationToken cancellationToken)
    {
        await using var store = _storeFactory();
        return await store.Characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> SaveAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var store = _storeFactory();
        return await store.Characters
            .UpdateAsync(record, expectedVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}
