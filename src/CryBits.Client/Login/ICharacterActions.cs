using CryBits.Client.Commands;

namespace CryBits.Client.Login;

/// <summary>The character requests the login flow makes, so the flow can be tested without a server.</summary>
public interface ICharacterActions
{
    /// <summary>The staff login confirmation waiting for the player, or <see langword="null"/> when none is.</summary>
    StaffLoginPending? PendingStaffLogin { get; }

    /// <summary>Lists the account's characters.</summary>
    Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates a character of one class with a look the class offers.</summary>
    Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        Guid classId,
        Guid lookId,
        CancellationToken cancellationToken = default
    );

    /// <summary>Deletes a character.</summary>
    Task<ClientCommandResult> DeleteCharacterAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>Enters the game with a character.</summary>
    Task<ClientCommandResult> SelectCharacterAsync(string characterId, CancellationToken cancellationToken = default);

    /// <summary>Confirms the staff login the server challenged.</summary>
    Task<ClientCommandResult> ConfirmStaffLoginAsync(CancellationToken cancellationToken = default);
}
