namespace CryBits.Persistence.Records;

/// <summary>What one owner keeps in one bank, as one row.</summary>
/// <param name="Owner">Who owns it, such as <c>character:…</c> or <c>account:…</c>; later a guild.</param>
/// <param name="BankId">The bank definition.</param>
/// <param name="StateJson">The contents. The server owns the format.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public sealed record BankRecord(string Owner, Guid BankId, string StateJson, DateTimeOffset UpdatedAt)
{
    /// <summary>The owner name of a character's own part.</summary>
    public static string CharacterOwner(Guid characterId) => "character:" + characterId.ToString("N");

    /// <summary>The owner name of the part an account shares.</summary>
    public static string AccountOwner(Guid accountId) => "account:" + accountId.ToString("N");
}
