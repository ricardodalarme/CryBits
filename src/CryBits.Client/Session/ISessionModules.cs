using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Client.Session;

/// <summary>What a session asks of the game's modules, without knowing how they are loaded.</summary>
public interface ISessionModules
{
    /// <summary>The frozen game model whose contracts the session speaks.</summary>
    GameModel Model { get; }

    /// <summary>Encodes one module command for the wire.</summary>
    /// <param name="type">The command's runtime type.</param>
    /// <param name="value">The command value.</param>
    /// <param name="number">The registered command number.</param>
    /// <param name="payload">The encoded payload bytes.</param>
    /// <returns><see langword="false"/> when the type is not a registered command or cannot be encoded.</returns>
    bool TryEncodeCommand(Type type, object value, out ushort number, out byte[] payload);

    /// <summary>Decodes one module event payload.</summary>
    /// <param name="number">The registered event number.</param>
    /// <param name="payload">The encoded payload bytes.</param>
    /// <param name="value">The decoded event value.</param>
    /// <returns><see langword="false"/> when the number is unknown or the bytes are malformed.</returns>
    bool TryDecodeEvent(ushort number, ReadOnlySpan<byte> payload, out object? value);

    /// <summary>Runs the handlers registered for a decoded module event.</summary>
    /// <param name="value">The decoded event.</param>
    /// <param name="sink">What the handler can do for the player.</param>
    /// <returns><see langword="true"/> when at least one handler ran.</returns>
    bool HandleEvent(object value, ISessionEventSink sink);

    /// <summary>The sounds the modules registered for a decoded event.</summary>
    /// <param name="value">The decoded event.</param>
    IEnumerable<AssetId> EventSounds(object value);
}

/// <summary>What a module's event handler can do for the player, as the session provides it.</summary>
public interface ISessionEventSink
{
    /// <summary>Shows one line to the player.</summary>
    /// <param name="message">The text to show.</param>
    void Log(string message);

    /// <summary>The client's key of an entity an event names, or an empty key when it names none.</summary>
    /// <param name="entity">A handle from the event.</param>
    EntityKey KeyOf(EntityHandle entity);

    /// <summary>Tells the screens, sounds and effects that something happened.</summary>
    /// <param name="raised">What happened.</param>
    void Publish(ClientEvent raised);

    /// <summary>The game's text for a key, so a module's messages can be translated.</summary>
    /// <param name="key">The localization key.</param>
    /// <returns>The translated text, or the key when the game has none.</returns>
    string Text(LocalizationKey key);

    /// <summary>The translated name of a definition, including the types modules add.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <param name="id">The definition.</param>
    /// <returns>Its name, or the id when the game holds no such definition.</returns>
    string NameOf<T>(ContentId<T> id)
        where T : Definition<T>;
}
