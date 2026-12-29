using System.Data.Common;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CryBits.Persistence.EntityFrameworkCore.Infrastructure;

/// <summary>
/// Maps provider exceptions onto the stable persistence failure codes.
/// </summary>
/// <remarks>
/// The mapping is the only place that understands provider-specific error numbers. Repositories catch
/// storage exceptions here so callers only ever see <see cref="Result"/> values.
/// </remarks>
internal static class StorageErrors
{
    private const int SqliteConstraint = 19;
    private const int SqliteConstraintUnique = 2067;
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintForeignKey = 787;
    private const int SqliteConstraintCheck = 275;
    private const int SqliteConstraintNotNull = 1299;

    private const string PostgresUniqueViolation = "23505";
    private const string PostgresForeignKeyViolation = "23503";
    private const string PostgresCheckViolation = "23514";
    private const string PostgresNotNullViolation = "23502";

    /// <summary>Returns <see langword="true"/> when the exception is a provider storage failure.</summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <returns><see langword="true"/> for a database or update failure.</returns>
    public static bool IsStorageFailure(Exception exception) =>
        exception is DbException or DbUpdateException or TimeoutException;

    /// <summary>Maps a storage failure onto a stable persistence error.</summary>
    /// <param name="exception">The provider exception.</param>
    /// <param name="operation">A short description of the attempted operation.</param>
    /// <returns>The stable error the repository returns.</returns>
    public static Error Map(Exception exception, string operation)
    {
        foreach (var inner in Flatten(exception))
        {
            if (IsDuplicate(inner))
            {
                return PersistenceErrors.DuplicateError($"{operation} conflicts with an existing unique key.");
            }

            if (IsInvariantViolation(inner))
            {
                return PersistenceErrors.InvalidStateError(
                    $"{operation} violates a durable invariant: {inner.Message}"
                );
            }
        }

        return PersistenceErrors.UnavailableError($"{operation} could not reach durable storage: {exception.Message}");
    }

    private static bool IsDuplicate(Exception exception) =>
        exception switch
        {
            PostgresException postgres => postgres.SqlState == PostgresUniqueViolation,
            SqliteException sqlite => sqlite.SqliteExtendedErrorCode
                is SqliteConstraintUnique
                    or SqliteConstraintPrimaryKey,
            _ => false,
        };

    private static bool IsInvariantViolation(Exception exception) =>
        exception switch
        {
            PostgresException postgres => postgres.SqlState
                is PostgresForeignKeyViolation
                    or PostgresCheckViolation
                    or PostgresNotNullViolation,
            SqliteException sqlite => sqlite.SqliteExtendedErrorCode
                is SqliteConstraintForeignKey
                    or SqliteConstraintCheck
                    or SqliteConstraintNotNull
                || (sqlite.SqliteErrorCode == SqliteConstraint && sqlite.SqliteExtendedErrorCode == 0),
            _ => false,
        };

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }
}
