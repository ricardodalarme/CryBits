using CryBits.Persistence.Models;

namespace CryBits.Persistence.Repositories;

/// <summary>
/// Persists world-scope game variables across server restarts.
/// </summary>
public interface IWorldVariableRepository
{
    /// <summary>Loads the persisted world variable state for <paramref name="scopeKey"/>, or <see langword="null"/> if none exists.</summary>
    Task<WorldVariableStateRecord?> GetAsync(string scopeKey, CancellationToken cancellationToken = default);

    /// <summary>Inserts or updates the persisted world variable JSON for <paramref name="scopeKey"/>.</summary>
    Task SaveAsync(string scopeKey, string stateJson, DateTimeOffset updatedAt, CancellationToken cancellationToken = default);
}
