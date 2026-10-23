using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory party repository that enforces one party per character.</summary>
internal sealed class InMemoryPartyRepository : IPartyRepository
{
    private readonly Dictionary<Guid, PartyRecord> _parties = [];
    private readonly Dictionary<Guid, Guid> _partyByCharacter = [];

    /// <inheritdoc />
    public Task<Result<PartyRecord>> GetByCharacterAsync(
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(
            _partyByCharacter.TryGetValue(characterId, out var partyId)
                ? Result<PartyRecord>.Ok(_parties[partyId])
                : Result<PartyRecord>.Fail(
                    PersistenceErrors.NotFoundError(
                        $"Character '{characterId}' does not belong to a party.")));
    }

    /// <inheritdoc />
    public Task<Result<PartyRecord>> CreateAsync(
        PartyRecord party,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);
        cancellationToken.ThrowIfCancellationRequested();

        if (_parties.ContainsKey(party.Id))
        {
            return Task.FromResult(
                Result<PartyRecord>.Fail(
                    PersistenceErrors.DuplicateError($"Party '{party.Id}' already exists.")));
        }

        foreach (var member in party.MemberCharacterIds)
        {
            if (_partyByCharacter.ContainsKey(member))
            {
                return Task.FromResult(
                    Result<PartyRecord>.Fail(
                        PersistenceErrors.DuplicateError(
                            $"Character '{member}' already belongs to a party.")));
            }
        }

        Store(party);
        return Task.FromResult(Result<PartyRecord>.Ok(party));
    }

    /// <inheritdoc />
    public Task<Result<PartyRecord>> AddMemberAsync(
        Guid partyId,
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_parties.TryGetValue(partyId, out var party))
        {
            return Task.FromResult(
                Result<PartyRecord>.Fail(
                    PersistenceErrors.NotFoundError($"Party '{partyId}' does not exist.")));
        }

        if (_partyByCharacter.ContainsKey(characterId))
        {
            return Task.FromResult(
                Result<PartyRecord>.Fail(
                    PersistenceErrors.DuplicateError(
                        $"Character '{characterId}' already belongs to a party.")));
        }

        var updated = party.AddMember(characterId);
        if (updated.IsFailure)
        {
            return Task.FromResult(updated);
        }

        _parties[partyId] = updated.Value;
        _partyByCharacter[characterId] = partyId;
        return Task.FromResult(updated);
    }

    /// <inheritdoc />
    public Task<Result<PartyRecord>> RemoveMemberAsync(
        Guid partyId,
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_parties.TryGetValue(partyId, out var party))
        {
            return Task.FromResult(
                Result<PartyRecord>.Fail(
                    PersistenceErrors.NotFoundError($"Party '{partyId}' does not exist.")));
        }

        var updated = party.RemoveMember(characterId);
        if (updated.IsFailure)
        {
            return Task.FromResult(updated);
        }

        _parties[partyId] = updated.Value;
        _partyByCharacter.Remove(characterId);
        return Task.FromResult(updated);
    }

    /// <inheritdoc />
    public Task<Result> DeleteAsync(Guid partyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_parties.Remove(partyId, out var party))
        {
            return Task.FromResult(
                Result.Fail(
                    PersistenceErrors.NotFoundError($"Party '{partyId}' does not exist.")));
        }

        foreach (var member in party.MemberCharacterIds)
        {
            _partyByCharacter.Remove(member);
        }

        return Task.FromResult(Result.Ok());
    }

    private void Store(PartyRecord party)
    {
        _parties.Add(party.Id, party);
        foreach (var member in party.MemberCharacterIds)
        {
            _partyByCharacter.Add(member, party.Id);
        }
    }
}
