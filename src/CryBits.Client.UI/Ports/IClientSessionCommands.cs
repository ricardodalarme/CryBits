namespace CryBits.Client.UI.Ports;

/// <summary>
/// The outcome of one client command the UI asked the session to perform.
/// </summary>
/// <remarks>
/// Expected failures travel in the value: a wrong password, a rejected character name, or a lost
/// connection is a normal outcome the screen must display, not an exception. The message is already
/// player-safe and never contains a credential.
/// </remarks>
public sealed class ClientCommandResult
{
    private ClientCommandResult(bool succeeded, string? error)
    {
        Succeeded = succeeded;
        Error = error;
    }

    /// <summary>Returns <see langword="true"/> when the command completed.</summary>
    public bool Succeeded { get; }

    /// <summary>The player-safe failure message, or <see langword="null"/> on success.</summary>
    public string? Error { get; }

    /// <summary>Creates a successful result.</summary>
    /// <returns>The result.</returns>
    public static ClientCommandResult Ok() => new(true, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The player-safe message; must not be empty.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException"><paramref name="error"/> is empty.</exception>
    public static ClientCommandResult Fail(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            throw new ArgumentException("A failed command requires a message.", nameof(error));
        }

        return new ClientCommandResult(false, error);
    }
}

/// <summary>
/// One character in the account's selectable list.
/// </summary>
/// <param name="Id">The stable character identity.</param>
/// <param name="Name">The character display name.</param>
/// <param name="Level">The character level.</param>
/// <param name="ClassName">The class display name, or empty when the content is not loaded.</param>
public sealed record CharacterSummary(string Id, string Name, int Level, string ClassName);

/// <summary>
/// The result of a character list request.
/// </summary>
/// <param name="Characters">The characters, possibly empty.</param>
/// <param name="Error">The player-safe failure message, or <see langword="null"/> on success.</param>
public sealed record CharacterListResult(
    IReadOnlyList<CharacterSummary> Characters,
    string? Error)
{
    /// <summary>Returns <see langword="true"/> when the list was fetched.</summary>
    public bool Succeeded => Error is null;

    /// <summary>Creates a successful list.</summary>
    /// <param name="characters">The characters.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Ok(IReadOnlyList<CharacterSummary> characters) => new(characters, null);

    /// <summary>Creates a failed list.</summary>
    /// <param name="error">The player-safe message.</param>
    /// <returns>The result.</returns>
    public static CharacterListResult Fail(string error) => new([], error);
}

/// <summary>
/// The ports the screens use to drive the client session.
/// </summary>
/// <remarks>
/// <para>
/// This is the only interface the screens know. W8-H (the client composition/host) implements it over the
/// protocol, the transport, and <c>ClientRuntime</c>; the tests implement it in memory. Nothing in the
/// screens reads a packet, a socket, or a simulation type, and no method returns a password.
/// </para>
/// <para>
/// Implementations must never throw for an expected failure. A network fault, a rejected credential, or a
/// full character list is a <see cref="ClientCommandResult"/> the screen can render.
/// </para>
/// </remarks>
public interface IClientSessionCommands
{
    /// <summary>Authenticates and requests the character list.</summary>
    /// <param name="username">The account name.</param>
    /// <param name="password">The password. The implementation must not retain it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>Fetches the account's characters.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The list or a failure.</returns>
    Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates a character on the authenticated account.</summary>
    /// <param name="name">The proposed character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a character after the player confirmed it.</summary>
    /// <param name="characterId">The character to delete.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default);

    /// <summary>Selects a character and starts entering its zone.</summary>
    /// <param name="characterId">The chosen character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default);

    /// <summary>Sends a chat line through the live session.</summary>
    /// <param name="message">The message text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default);

    /// <summary>Reconnects after a lost connection.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Leaves the live session and returns to the login screen.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves the display label of an item for the HUD and the inventory.
/// </summary>
/// <remarks>
/// The label comes from the active content revision and its localization set. The screens never hold a
/// definition; they ask this port. A host without content returns an empty label rather than an id, which
/// keeps the HUD readable while the revision loads.
/// </remarks>
public interface IItemLabelResolver
{
    /// <summary>Resolves the label of an item.</summary>
    /// <param name="item">The item identity.</param>
    /// <returns>The localized label, or empty when the item or its text is unavailable.</returns>
    string Resolve(CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition> item);
}

/// <summary>
/// The placeholder session port used before the client host is composed.
/// </summary>
/// <remarks>
/// Every screen stays usable and shows a precise "not connected" error instead of a null reference. The
/// host replaces this registration; no screen checks which implementation it received.
/// </remarks>
public sealed class UnavailableClientSessionCommands : IClientSessionCommands
{
    /// <summary>The message every command returns.</summary>
    public const string NotConnected = "The client is not connected. Start it from the client host.";

    /// <inheritdoc />
    public Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CharacterListResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Fail(NotConnected));

    /// <inheritdoc />
    public Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());
}

/// <summary>
/// The placeholder item-label resolver used before content is active.
/// </summary>
public sealed class EmptyItemLabelResolver : IItemLabelResolver
{
    /// <inheritdoc />
    public string Resolve(CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition> item) =>
        string.Empty;
}
