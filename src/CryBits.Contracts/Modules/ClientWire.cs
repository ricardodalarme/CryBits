using System.Buffers;
using System.Reflection;

namespace CryBits.Contracts.Modules;

/// <summary>
/// A component with its own layout on the wire, for one whose struct bytes are too large to send. The server
/// and the client both use it, so it is declared on the component.
/// </summary>
/// <remarks>
/// A codec may send only the parts that changed. The server then keeps the last value the client confirmed, and
/// the parts it sent since, and gives both to <see cref="Write"/> as a mask.
/// </remarks>
public interface IClientCodec<TSelf>
    where TSelf : unmanaged, IClientCodec<TSelf>
{
    /// <summary>Whether <see cref="Write"/> can leave out the parts a client already has.</summary>
    static virtual bool SendsChanges => false;

    /// <summary>One bit for each part of <paramref name="current"/> that differs from <paramref name="sent"/>.</summary>
    static virtual ulong Changes(in TSelf sent, in TSelf current) => ulong.MaxValue;

    /// <summary>Writes a value.</summary>
    /// <param name="writer">Where the body goes.</param>
    /// <param name="value">The value the client may see.</param>
    /// <param name="parts">The parts the client may lack; <see cref="ulong.MaxValue"/> for the whole value.</param>
    static abstract void Write(IBufferWriter<byte> writer, in TSelf value, ulong parts);

    /// <summary>Reads a body over what the client holds.</summary>
    /// <param name="body">One body <see cref="Write"/> produced.</param>
    /// <param name="value">What the client holds, or the default; changed parts are replaced.</param>
    /// <returns>False when the body is malformed. <paramref name="value"/> is then left as it was.</returns>
    static abstract bool TryRead(ReadOnlySpan<byte> body, ref TSelf value);
}

/// <summary>
/// How one component travels: its client view (<see cref="IClientForm{TSelf}"/>) and its layout
/// (<see cref="IClientCodec{T}"/>, or else the bytes of the struct).
/// </summary>
public class ClientWire<T>
    where T : unmanaged
{
    /// <summary>The wire of <typeparamref name="T"/>, found once from what the struct implements.</summary>
    public static ClientWire<T> Instance { get; } = Create();

    private readonly Func<T, T>? _form;

    private protected ClientWire()
    {
        _form = Form();
    }

    /// <summary>Whether the layout can send only what changed.</summary>
    public virtual bool SendsChanges => false;

    /// <summary>The value without what clients must not learn.</summary>
    public T See(T value) => _form is null ? value : _form(value);

    /// <summary>The parts of <paramref name="current"/> that differ from <paramref name="sent"/>.</summary>
    public virtual ulong Changes(in T sent, in T current) => ulong.MaxValue;

    /// <summary>Writes a value a client may see.</summary>
    public virtual void Write(IBufferWriter<byte> writer, in T value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(ComponentBytes.Of(in value));
    }

    /// <summary>Reads a body over what the client holds.</summary>
    /// <returns>False when the body is malformed.</returns>
    public virtual bool TryRead(ReadOnlySpan<byte> body, ref T value)
    {
        if (!ComponentBytes.TryRead(body, out T read))
        {
            return false;
        }

        value = read;
        return true;
    }

    // Bound through the interface, so an explicitly implemented client form is found too.
    private static Func<T, T>? Form()
    {
        if (
            !typeof(T)
                .GetInterfaces()
                .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IClientForm<>))
        )
        {
            return null;
        }

        var bind = typeof(ClientForm).GetMethod(nameof(ClientForm.Of), BindingFlags.Static | BindingFlags.NonPublic)!;
        return (Func<T, T>)bind.MakeGenericMethod(typeof(T)).Invoke(null, null)!;
    }

    private static ClientWire<T> Create()
    {
        var codec = typeof(T)
            .GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IClientCodec<>));
        return codec
            ? (ClientWire<T>)Activator.CreateInstance(typeof(CodecWire<>).MakeGenericType(typeof(T)), nonPublic: true)!
            : new ClientWire<T>();
    }
}

internal static class ClientForm
{
    internal static Func<TForm, TForm> Of<TForm>()
        where TForm : unmanaged, IClientForm<TForm> => TForm.ForClients;
}

internal sealed class CodecWire<T> : ClientWire<T>
    where T : unmanaged, IClientCodec<T>
{
    private CodecWire() { }

    public override bool SendsChanges => T.SendsChanges;

    public override ulong Changes(in T sent, in T current) => T.Changes(in sent, in current);

    public override void Write(IBufferWriter<byte> writer, in T value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        T.Write(writer, in value, parts);
    }

    public override bool TryRead(ReadOnlySpan<byte> body, ref T value) => T.TryRead(body, ref value);
}
