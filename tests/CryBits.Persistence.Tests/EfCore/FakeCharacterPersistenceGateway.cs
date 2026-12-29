using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// An in-memory character gateway that records writes and can inject conflicts or block a save.
/// </summary>
/// <remarks>
/// The worker tests must be deterministic, so the gateway never sleeps: a test blocks a save with a
/// <see cref="TaskCompletionSource"/> and releases it when the interesting state has been observed.
/// </remarks>
internal sealed class FakeCharacterPersistenceGateway : ICharacterPersistenceGateway
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, CharacterRecord> _stored = [];
    private readonly List<SaveCall> _saves = [];
    private readonly List<Guid> _loads = [];
    private readonly HashSet<int> _conflictingSaves = [];
    private int _active;
    private int _maxConcurrent;

    /// <summary>A hook awaited before a save is applied, used to hold a save open.</summary>
    public Func<int, Task>? BeforeSave { get; set; }

    /// <summary>The recorded save calls.</summary>
    public IReadOnlyList<SaveCall> Saves
    {
        get
        {
            lock (_gate)
            {
                return [.. _saves];
            }
        }
    }

    /// <summary>The recorded load calls.</summary>
    public IReadOnlyList<Guid> Loads
    {
        get
        {
            lock (_gate)
            {
                return [.. _loads];
            }
        }
    }

    /// <summary>The highest number of saves that ran at the same time.</summary>
    public int MaxConcurrentSaves => Volatile.Read(ref _maxConcurrent);

    /// <summary>Seeds the stored state without recording a save.</summary>
    /// <param name="record">The record to store.</param>
    public void Seed(CharacterRecord record)
    {
        lock (_gate)
        {
            _stored[record.Id] = record;
        }
    }

    /// <summary>Returns the currently stored record.</summary>
    /// <param name="characterId">The character identity.</param>
    /// <returns>The stored record.</returns>
    public CharacterRecord Stored(Guid characterId)
    {
        lock (_gate)
        {
            return _stored[characterId];
        }
    }

    /// <summary>Makes the given 1-based save call lose to a newer stored version.</summary>
    /// <param name="saveNumbers">The 1-based save numbers that conflict.</param>
    public void ConflictOn(params int[] saveNumbers)
    {
        lock (_gate)
        {
            foreach (var number in saveNumbers)
            {
                _conflictingSaves.Add(number);
            }
        }
    }

    /// <inheritdoc />
    public Task<Result<CharacterRecord>> LoadAsync(Guid characterId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _loads.Add(characterId);
            return Task.FromResult(
                _stored.TryGetValue(characterId, out var stored)
                    ? Result<CharacterRecord>.Ok(stored)
                    : Result<CharacterRecord>.Fail(
                        PersistenceErrors.NotFoundError($"Character {characterId} does not exist.")
                    )
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> SaveAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken
    )
    {
        int saveNumber;
        lock (_gate)
        {
            _saves.Add(new SaveCall(record, expectedVersion));
            saveNumber = _saves.Count;
        }

        var active = Interlocked.Increment(ref _active);
        UpdateMax(active);
        try
        {
            if (BeforeSave is not null)
            {
                await BeforeSave(saveNumber).ConfigureAwait(false);
            }

            lock (_gate)
            {
                if (FailSaves > 0)
                {
                    FailSaves--;
                    return Result<CharacterRecord>.Fail(PersistenceErrors.UnavailableError("Injected outage."));
                }

                if (_conflictingSaves.Contains(saveNumber))
                {
                    return Result<CharacterRecord>.Fail(PersistenceErrors.ConflictError("Injected conflict."));
                }

                if (!_stored.TryGetValue(record.Id, out var current))
                {
                    return Result<CharacterRecord>.Fail(
                        PersistenceErrors.NotFoundError($"Character {record.Id} does not exist.")
                    );
                }

                if (current.Version != expectedVersion)
                {
                    return Result<CharacterRecord>.Fail(PersistenceErrors.ConflictError("Injected stale version."));
                }

                var stored = record with { Version = expectedVersion + 1 };
                _stored[record.Id] = stored;
                if (LoseAnswers > 0)
                {
                    LoseAnswers--;
                    throw new IOException("Injected lost answer.");
                }

                return Result<CharacterRecord>.Ok(stored);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    /// <summary>The number of single saves that still fail before one succeeds.</summary>
    public int FailSaves { get; set; }

    /// <summary>The number of single saves that commit and then lose their answer.</summary>
    public int LoseAnswers { get; set; }

    /// <summary>The number of joint saves that still fail before one succeeds.</summary>
    public int FailJointSaves { get; set; }

    /// <summary>The number of joint saves that are cancelled before one succeeds.</summary>
    public int CancelJointSaves { get; set; }

    /// <summary>When set, every joint save fails with a version conflict.</summary>
    public bool AlwaysConflictJointSaves { get; set; }

    /// <summary>The joint saves that were applied.</summary>
    public List<ImmutableArray<CharacterRecord>> JointSaves { get; } = [];

    /// <summary>The outbox changes written with the applied joint saves.</summary>
    public List<ImmutableArray<OutboxMessage>> JointChanges { get; } = [];

    /// <inheritdoc />
    public Task<Result<ImmutableArray<CharacterRecord>>> SaveTogetherAsync(
        ImmutableArray<CharacterRecord> records,
        ImmutableArray<OutboxMessage> changes,
        CancellationToken cancellationToken
    )
    {
        lock (_gate)
        {
            if (FailJointSaves > 0)
            {
                FailJointSaves--;
                return Task.FromResult(
                    Result<ImmutableArray<CharacterRecord>>.Fail(PersistenceErrors.UnavailableError("Injected outage."))
                );
            }

            if (CancelJointSaves > 0)
            {
                CancelJointSaves--;
                throw new OperationCanceledException();
            }

            if (AlwaysConflictJointSaves)
            {
                return Task.FromResult(
                    Result<ImmutableArray<CharacterRecord>>.Fail(
                        PersistenceErrors.ConflictError("Injected permanent conflict.")
                    )
                );
            }

            // Unseeded characters are accepted, so most tests need no setup.
            foreach (var record in records)
            {
                if (_stored.Count > 0 && !_stored.ContainsKey(record.Id))
                {
                    return Task.FromResult(
                        Result<ImmutableArray<CharacterRecord>>.Fail(
                            PersistenceErrors.NotFoundError("Injected missing character.")
                        )
                    );
                }

                if (_stored.TryGetValue(record.Id, out var current) && current.Version != record.Version)
                {
                    return Task.FromResult(
                        Result<ImmutableArray<CharacterRecord>>.Fail(
                            PersistenceErrors.ConflictError("Injected stale version.")
                        )
                    );
                }
            }

            ImmutableArray<CharacterRecord> stored =
            [
                .. records.Select(record => record with { Version = record.Version + 1 }),
            ];
            foreach (var record in stored)
            {
                _stored[record.Id] = record;
            }

            JointChanges.Add([.. changes]);
            JointSaves.Add(stored);
            return Task.FromResult(Result<ImmutableArray<CharacterRecord>>.Ok(stored));
        }
    }

    private void UpdateMax(int active)
    {
        while (true)
        {
            var current = Volatile.Read(ref _maxConcurrent);
            if (active <= current || Interlocked.CompareExchange(ref _maxConcurrent, active, current) == current)
            {
                return;
            }
        }
    }

    /// <summary>One recorded save call.</summary>
    /// <param name="Record">The record handed to the gateway.</param>
    /// <param name="ExpectedVersion">The expected version of the call.</param>
    internal sealed record SaveCall(CharacterRecord Record, long ExpectedVersion);
}
