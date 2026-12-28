using System.Text.Json;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.EntityFrameworkCore.Mapping;

/// <summary>
/// Maps between the stored entities and the immutable durable records.
/// </summary>
/// <remarks>
/// The mapping is total in one direction (a validated record always maps to a row) and fallible in the
/// other: a row whose stored document is unreadable becomes <c>persistence.invalid_state</c> instead of
/// an exception escaping the provider.
/// </remarks>
internal static class RecordMapping
{
    /// <summary>Maps an account record to its stored row.</summary>
    /// <param name="record">The account record.</param>
    /// <returns>A new row.</returns>
    public static AccountEntity ToEntity(AccountRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new AccountEntity
        {
            Id = record.Id,
            UsernameNormalized = record.UsernameNormalized,
            UsernameDisplay = record.UsernameDisplay,
            PasswordHash = record.PasswordHash,
            PasswordScheme = record.PasswordScheme,
            Access = record.Access,
            Status = record.Status,
            Version = record.Version,
            CreatedAt = record.CreatedAt.ToUniversalTime(),
            UpdatedAt = record.UpdatedAt.ToUniversalTime(),
            RecoveryCodeHash = record.RecoveryCodeHash,
            RecoveryCodeScheme = record.RecoveryCodeScheme,
            PasswordResetTokenHash = record.PasswordResetTokenHash,
            PasswordResetTokenScheme = record.PasswordResetTokenScheme,
            PasswordResetTokenExpiresAt = record.PasswordResetTokenExpiresAt?.ToUniversalTime(),
            MuteExpiresAt = record.MuteExpiresAt?.ToUniversalTime(),
        };
    }

    /// <summary>Maps an account row to its durable record.</summary>
    /// <param name="entity">The stored row.</param>
    /// <returns>The account record.</returns>
    public static AccountRecord ToRecord(AccountEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new AccountRecord(
            entity.Id,
            entity.UsernameNormalized,
            entity.UsernameDisplay,
            entity.PasswordHash,
            entity.PasswordScheme,
            entity.Access,
            entity.Status,
            entity.Version,
            entity.CreatedAt,
            entity.UpdatedAt,
            entity.RecoveryCodeHash,
            entity.RecoveryCodeScheme,
            entity.PasswordResetTokenHash,
            entity.PasswordResetTokenScheme,
            entity.PasswordResetTokenExpiresAt,
            entity.MuteExpiresAt
        );
    }

    /// <summary>Maps a character record to its stored row.</summary>
    /// <param name="record">The character record.</param>
    /// <returns>A new row.</returns>
    public static CharacterEntity ToEntity(CharacterRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var saved = CharacterStateJson.ToSaved(record.State);
        return new CharacterEntity
        {
            Id = record.Id,
            AccountId = record.AccountId,
            NameNormalized = record.NameNormalized,
            NameDisplay = record.NameDisplay,
            ClassId = record.ClassId.Value,
            ZoneId = saved.Zone,
            MapId = saved.Map,
            WorldX = saved.X,
            WorldY = saved.Y,
            Facing = saved.Facing,
            Floor = saved.Floor,
            Level = saved.Level,
            PlayedTicks = saved.PlayedTicks,
            GoodsJson = JsonSerializer.Serialize(saved.Goods, CharacterStateJsonContext.Default.SavedGoods),
            SectionsJson = JsonSerializer.Serialize(
                saved.Sections,
                CharacterStateJsonContext.Default.SavedSectionArray
            ),
            ContentRevision = record.ContentRevision.Value,
            Version = record.Version,
            CreatedAt = record.CreatedAt.ToUniversalTime(),
            UpdatedAt = record.UpdatedAt.ToUniversalTime(),
            LastSeenAt = record.LastSeenAt?.ToUniversalTime(),
        };
    }

    /// <summary>Maps a character row to its durable record.</summary>
    /// <param name="entity">The stored row.</param>
    /// <returns>The character record, or <c>persistence.invalid_state</c> when the row is unreadable.</returns>
    public static Result<CharacterRecord> ToRecord(CharacterEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return CharacterStateJson.Read(() =>
        {
            var state = CharacterStateJson.FromSaved(
                new SavedCharacter(
                    entity.ZoneId,
                    entity.MapId,
                    entity.WorldX,
                    entity.WorldY,
                    entity.Facing,
                    entity.ClassId,
                    entity.NameDisplay,
                    entity.Level,
                    entity.PlayedTicks,
                    entity.LastSeenAt ?? entity.UpdatedAt,
                    CharacterStateJson.Parse(entity.GoodsJson, CharacterStateJsonContext.Default.SavedGoods),
                    CharacterStateJson.Parse(entity.SectionsJson, CharacterStateJsonContext.Default.SavedSectionArray),
                    entity.Floor
                )
            );
            return new CharacterRecord(
                entity.Id,
                entity.AccountId,
                entity.NameNormalized,
                entity.NameDisplay,
                state.ClassId,
                state,
                new ContentRevision(entity.ContentRevision),
                entity.Version,
                entity.CreatedAt,
                entity.UpdatedAt,
                entity.LastSeenAt
            );
        });
    }

    /// <summary>Maps a content revision row to the durable record.</summary>
    /// <param name="entity">The stored row.</param>
    /// <returns>The revision record, or <c>persistence.invalid_state</c> when the row is corrupt.</returns>
    public static Result<ContentRevisionRecord> ToRecord(ContentRevisionEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        try
        {
            return Result<ContentRevisionRecord>.Ok(
                new ContentRevisionRecord(
                    entity.Id,
                    entity.ParentId,
                    entity.Status,
                    ContentHash.Parse(entity.SchemaHash),
                    ContentHash.Parse(entity.ManifestHash),
                    entity.BundleUri,
                    entity.CreatedBy,
                    entity.CreatedAt,
                    entity.PromotedAt
                )
            );
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            return Result<ContentRevisionRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Content revision {entity.Id} violates a durable invariant: {exception.Message}"
                )
            );
        }
    }

    /// <summary>Maps an outbox row to the durable message.</summary>
    /// <param name="entity">The stored row.</param>
    /// <returns>The outbox message.</returns>
    public static Outbox.OutboxMessage ToRecord(OutboxMessageEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new Outbox.OutboxMessage(
            entity.Id,
            entity.Type,
            entity.PayloadJson,
            entity.OccurredAt,
            entity.ProcessedAt,
            entity.Attempts,
            entity.NextAttemptAt,
            entity.LastError,
            entity.DeadLetteredAt
        );
    }

    /// <summary>Maps an outbox message to its stored row.</summary>
    /// <param name="message">The outbox message.</param>
    /// <returns>A new row.</returns>
    public static OutboxMessageEntity ToEntity(Outbox.OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new OutboxMessageEntity
        {
            Id = message.Id,
            Type = message.Type,
            PayloadJson = message.PayloadJson,
            OccurredAt = message.OccurredAt.ToUniversalTime(),
            ProcessedAt = message.ProcessedAt?.ToUniversalTime(),
            Attempts = message.Attempts,
            NextAttemptAt = message.NextAttemptAt?.ToUniversalTime(),
            LastError = message.LastError,
            DeadLetteredAt = message.DeadLetteredAt?.ToUniversalTime(),
        };
    }
}
