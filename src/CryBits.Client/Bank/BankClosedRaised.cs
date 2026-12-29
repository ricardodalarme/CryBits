using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Bank;

/// <summary>The server closed the local player's bank.</summary>
public sealed record BankClosedRaised : ClientEvent
{
    /// <summary>Creates a bank-closed event.</summary>
    public static BankClosedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
