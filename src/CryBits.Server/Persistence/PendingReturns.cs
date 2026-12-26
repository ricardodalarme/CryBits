using CryBits.Persistence.Models;

namespace CryBits.Server.Persistence;

/// <summary>
/// The stacks a character dropped that nobody has picked up, kept in a reserved section of its durable record.
/// </summary>
/// <remarks>
/// The ground is not saved. A dropped stack therefore stays listed in the dropper's record, written in the
/// same row as the inventory it left, until a pickup or an expiry removes it. An entry whose ground stack no
/// longer exists (restart, kill, zone teardown) goes back into the inventory when the character next enters
/// the world, again in one row write, so it can be neither lost nor copied.
/// </remarks>
internal static class PendingReturns
{
    /// <summary>The reserved section name.</summary>
    /// <summary>Lists the entries of a record.</summary>
    public static List<PendingReturn> Read(CharacterRecord record) =>
        [.. record.State.Owed.Select(owed => new PendingReturn(owed.Item.Value, owed.Amount, owed.MaxStack))];

    public static CharacterRecord With(CharacterRecord record, IReadOnlyList<PendingReturn> list)
    {
        if (list.Count == 0 && record.State.Owed.IsEmpty)
        {
            return record;
        }

        // The row's version and timestamps belong to whoever writes the record, so only the document changes.
        return record with
        {
            State = record.State with
            {
                Owed = [.. list.Select(entry => new OwedItemState(new(entry.Item), entry.Amount, entry.MaxStack))],
            },
        };
    }

    public static CharacterRecord Add(CharacterRecord record, PendingReturn entry)
    {
        var list = Read(record);
        var index = list.FindIndex(other => other.Item == entry.Item);
        if (index < 0)
        {
            list.Add(entry);
        }
        else
        {
            var amount = (int)Math.Min(int.MaxValue, (long)list[index].Amount + entry.Amount);
            list[index] = entry with { Amount = amount };
        }

        return With(record, list);
    }

    /// <summary>Removes an amount of an item, once its ground stack was picked up or expired.</summary>
    public static CharacterRecord Remove(CharacterRecord record, Guid item, int amount)
    {
        var list = Read(record);
        var index = list.FindIndex(entry => entry.Item == item);
        if (index < 0)
        {
            return record;
        }

        if (list[index].Amount > amount)
        {
            list[index] = list[index] with { Amount = list[index].Amount - amount };
        }
        else
        {
            list.RemoveAt(index);
        }

        return With(record, list);
    }
}

/// <summary>The dropped stacks of one item that may have to be returned.</summary>
/// <param name="Item">The item definition.</param>
/// <param name="Amount">The total amount.</param>
/// <param name="MaxStack">The stacking limit when the latest of them was dropped.</param>
internal readonly record struct PendingReturn(Guid Item, int Amount, int MaxStack);
