using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Bank;

namespace CryBits.Client.Bank;

/// <summary>The local player's open bank, sent on opening and after every change.</summary>
public sealed record BankShownRaised : ClientEvent
{
    /// <summary>Creates a bank-shown event.</summary>
    public static BankShownRaised Create(EntityKey entity, BankShownEvent bank) =>
        new()
        {
            ServerTick = (ulong)bank.Tick.Value,
            Subject = entity,
            Bank = bank,
        };

    /// <summary>The bank and what it holds.</summary>
    public BankShownEvent? Bank { get; init; }
}
