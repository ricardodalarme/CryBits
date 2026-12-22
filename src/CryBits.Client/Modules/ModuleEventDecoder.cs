using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;

namespace CryBits.Client.Modules;

/// <summary>Decodes module events by the event numbers of a frozen game model.</summary>
/// <remarks>
/// Reading never throws: malformed or unknown event bytes return <see langword="false"/> and are
/// counted as a decode failure by the session, so a newer server cannot take the client down.
/// </remarks>
public sealed class ModuleEventDecoder : IContractVisitor
{
    private delegate bool Decode(ReadOnlySpan<byte> payload, Func<EntityHandle, EntityHandle>? entities, out object? value);

    private readonly Dictionary<ushort, Decode> _decoders = [];

    /// <summary>Builds the decoder from every event the game registers.</summary>
    /// <param name="model">The frozen game model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ModuleEventDecoder(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.VisitEvents(this);
    }

    /// <summary>Decodes one event payload.</summary>
    /// <param name="number">The registered event number.</param>
    /// <param name="payload">The encoded payload bytes.</param>
    /// <param name="entities">Maps entity aliases in the payload, or <see langword="null"/> for identity.</param>
    /// <param name="value">The decoded event value.</param>
    /// <returns><see langword="false"/> when the number is unknown or the bytes are malformed.</returns>
    public bool TryDecode(
        ushort number,
        ReadOnlySpan<byte> payload,
        Func<EntityHandle, EntityHandle>? entities,
        out object? value)
    {
        if (_decoders.TryGetValue(number, out var decode))
        {
            return decode(payload, entities, out value);
        }

        value = null;
        return false;
    }

    /// <inheritdoc />
    public void Contract<T>(string name, ushort number)
        where T : struct, IWireContract<T> =>
        _decoders[number] = (ReadOnlySpan<byte> payload, Func<EntityHandle, EntityHandle>? entities, out object? value) =>
        {
            if (WireContract.TryRead<T>(payload, entities, out var typed))
            {
                value = typed;
                return true;
            }

            value = null;
            return false;
        };
}
