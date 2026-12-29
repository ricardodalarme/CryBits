using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Persistence.Transactions;

namespace CryBits.Persistence.Tests.Transactions.Fakes;

/// <summary>
/// An in-memory unit of work that models a shared provider scope: <see cref="SaveChangesAsync"/>
/// flushes staged changes but only <see cref="ITransaction.CommitAsync"/> makes them durable.
/// </summary>
internal sealed class InMemoryUnitOfWork : IUnitOfWork
{
    private readonly Lock _gate = new();
    private readonly List<string> _durable = [];
    private readonly List<string> _staged = [];
    private InMemoryTransaction? _open;

    /// <summary>The changes that have been committed (or flushed outside a transaction).</summary>
    public IReadOnlyList<string> Durable
    {
        get
        {
            lock (_gate)
            {
                return _durable.ToArray();
            }
        }
    }

    /// <summary>The changes flushed inside the open transaction but not yet committed.</summary>
    public IReadOnlyList<string> Pending
    {
        get
        {
            lock (_gate)
            {
                return _open?.Pending.ToArray() ?? [];
            }
        }
    }

    /// <summary>The number of successful <see cref="SaveChangesAsync"/> calls.</summary>
    public int SaveCount { get; private set; }

    /// <summary>The number of successful commits.</summary>
    public int CommitCount { get; private set; }

    /// <summary>The number of successful rollbacks.</summary>
    public int RollbackCount { get; private set; }

    /// <summary>Whether a transaction is currently open.</summary>
    public bool HasOpenTransaction
    {
        get
        {
            lock (_gate)
            {
                return _open is not null;
            }
        }
    }

    /// <summary>Stages a change, as a repository would before a flush.</summary>
    /// <param name="change">The change marker.</param>
    public void Stage(string change)
    {
        lock (_gate)
        {
            _staged.Add(change);
        }
    }

    /// <inheritdoc />
    public Task<Result<ITransaction>> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_open is not null)
            {
                return Task.FromResult(
                    Result<ITransaction>.Fail(
                        PersistenceErrors.InvalidStateError("Nested transactions are not supported.")
                    )
                );
            }

            var transaction = new InMemoryTransaction(this);
            _open = transaction;
            return Task.FromResult(Result<ITransaction>.Ok(transaction));
        }
    }

    /// <inheritdoc />
    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            SaveCount++;
            if (_open is null)
            {
                _durable.AddRange(_staged);
            }
            else
            {
                _open.Pending.AddRange(_staged);
            }

            _staged.Clear();
            return Task.FromResult(Result.Ok());
        }
    }

    private Result Commit(InMemoryTransaction transaction)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_open, transaction) || transaction.IsCompleted)
            {
                return Result.Fail(
                    PersistenceErrors.InvalidStateError("The transaction is not open in this unit of work.")
                );
            }

            _durable.AddRange(transaction.Pending);
            transaction.Pending.Clear();
            transaction.MarkCompleted();
            _open = null;
            CommitCount++;
            return Result.Ok();
        }
    }

    private Result Rollback(InMemoryTransaction transaction)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_open, transaction) || transaction.IsCompleted)
            {
                return Result.Fail(
                    PersistenceErrors.InvalidStateError("The transaction is not open in this unit of work.")
                );
            }

            transaction.Pending.Clear();
            transaction.MarkCompleted();
            _open = null;
            RollbackCount++;
            return Result.Ok();
        }
    }

    private void DisposeUncommitted(InMemoryTransaction transaction)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_open, transaction) && !transaction.IsCompleted)
            {
                transaction.Pending.Clear();
                transaction.MarkCompleted();
                _open = null;
                RollbackCount++;
            }
        }
    }

    private sealed class InMemoryTransaction : ITransaction
    {
        private readonly InMemoryUnitOfWork _owner;

        public InMemoryTransaction(InMemoryUnitOfWork owner)
        {
            _owner = owner;
        }

        public List<string> Pending { get; } = [];

        public bool IsCompleted { get; private set; }

        public Task<Result> CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_owner.Commit(this));
        }

        public Task<Result> RollbackAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_owner.Rollback(this));
        }

        public ValueTask DisposeAsync()
        {
            _owner.DisposeUncommitted(this);
            return ValueTask.CompletedTask;
        }

        public void MarkCompleted() => IsCompleted = true;
    }
}
