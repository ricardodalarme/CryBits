namespace CryBits.Gameplay.Shared.Bank;

/// <summary>Where a stack lies while a bank is open.</summary>
public enum BankPlace : byte
{
    /// <summary>The character's bag.</summary>
    Bag = 0,

    /// <summary>The part of the bank only this character has.</summary>
    Personal = 1,

    /// <summary>The part every character of the account sees, one at a time.</summary>
    Shared = 2,
}
