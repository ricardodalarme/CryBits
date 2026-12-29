using CryBits.Persistence.Records;

namespace CryBits.Persistence.Repositories;

/// <summary>What banks hold.</summary>
public interface IBankRepository
{
    /// <summary>Reads every bank of the given owners.</summary>
    Task<IReadOnlyList<BankRecord>> ListAsync(
        IReadOnlyCollection<string> owners,
        CancellationToken cancellationToken = default
    );

    /// <summary>Writes one bank over what was stored.</summary>
    Task SaveAsync(BankRecord record, CancellationToken cancellationToken = default);
}
