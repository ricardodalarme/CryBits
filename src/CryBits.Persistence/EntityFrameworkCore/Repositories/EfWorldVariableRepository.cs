using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>EF Core implementation of <see cref="IWorldVariableRepository"/>.</summary>
internal sealed class EfWorldVariableRepository : IWorldVariableRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over <paramref name="context"/>.</summary>
    public EfWorldVariableRepository(CryBitsDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public async Task<WorldVariableStateRecord?> GetAsync(
        string scopeKey,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        var entity = await _context
            .WorldVariables.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ScopeKey == scopeKey, cancellationToken)
            .ConfigureAwait(false);

        return entity is null
            ? null
            : new WorldVariableStateRecord(entity.ScopeKey, entity.StateJson, entity.Version, entity.UpdatedAt);
    }

    /// <inheritdoc />
    public async Task SaveAsync(
        string scopeKey,
        string stateJson,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        ArgumentNullException.ThrowIfNull(stateJson);

        var existing = await _context
            .WorldVariables.FirstOrDefaultAsync(row => row.ScopeKey == scopeKey, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            _context.WorldVariables.Add(
                new WorldVariableStateEntity
                {
                    ScopeKey = scopeKey,
                    StateJson = stateJson,
                    Version = 1,
                    UpdatedAt = updatedAt,
                }
            );
        }
        else
        {
            existing.StateJson = stateJson;
            existing.Version++;
            existing.UpdatedAt = updatedAt;
        }

        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _context.ChangeTracker.Clear();
    }
}
