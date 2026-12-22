using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;

namespace CryBits.Client.Modules;

/// <summary>Encodes module commands by the command numbers of a frozen game model.</summary>
/// <remarks>
/// The table is built once at startup from <see cref="GameModel.VisitCommands"/>, so the network path
/// never reflects over a command type. Entity handles in a command are the target aliases the client
/// already holds; the server's decoder resolves them back to zone-local handles.
/// </remarks>
public sealed class ModuleCommandEncoder : IContractVisitor
{
    private delegate bool Encode(object value, out ushort number, out byte[] payload);

    private readonly Dictionary<Type, Encode> _encoders = [];

    /// <summary>Builds the encoder from every command the game registers.</summary>
    /// <param name="model">The frozen game model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ModuleCommandEncoder(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.VisitCommands(this);
    }

    /// <summary>Encodes one command value.</summary>
    /// <param name="type">The command's runtime type.</param>
    /// <param name="value">The command value.</param>
    /// <param name="number">The registered command number.</param>
    /// <param name="payload">The encoded payload bytes.</param>
    /// <returns><see langword="false"/> when the type is not a registered command or cannot be encoded.</returns>
    public bool TryEncode(Type type, object value, out ushort number, out byte[] payload)
    {
        if (_encoders.TryGetValue(type, out var encode))
        {
            return encode(value, out number, out payload);
        }

        number = 0;
        payload = [];
        return false;
    }

    /// <inheritdoc />
    public void Contract<T>(string name, ushort number)
        where T : struct, IWireContract<T> =>
        _encoders[typeof(T)] = (object value, out ushort registered, out byte[] payload) =>
        {
            registered = number;
            if (value is not T typed)
            {
                payload = [];
                return false;
            }

            try
            {
                payload = WireContract.ToBytes(in typed);
                return true;
            }
            catch (InvalidOperationException)
            {
                payload = [];
                return false;
            }
        };
}
