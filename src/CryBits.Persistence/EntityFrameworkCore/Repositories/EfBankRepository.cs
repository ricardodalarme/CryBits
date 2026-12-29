using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

internal sealed class EfBankRepository(CryBitsDbContext context) : IBankRepository
{
    public async Task<IReadOnlyList<BankRecord>> ListAsync(
        IReadOnlyCollection<string> owners,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(owners);
        return await context
            .Banks.AsNoTracking()
            .Where(row => owners.Contains(row.Owner))
            .Select(row => new BankRecord(row.Owner, row.BankId, row.StateJson, row.UpdatedAt))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SaveAsync(BankRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        var row = await context
            .Banks.FirstOrDefaultAsync(
                found => found.Owner == record.Owner && found.BankId == record.BankId,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (row is null)
        {
            row = new BankEntity { Owner = record.Owner, BankId = record.BankId };
            context.Banks.Add(row);
        }

        row.StateJson = record.StateJson;
        row.UpdatedAt = record.UpdatedAt;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        context.Entry(row).State = EntityState.Detached;
    }
}
