using System.Globalization;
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
    public const string SectionName = ModuleSaveSection.PendingReturnsName;

    /// <summary>Lists the entries of a record.</summary>
    public static List<PendingReturn> Read(CharacterRecord record)
    {
        var list = new List<PendingReturn>();
        foreach (var section in record.State.Sections)
        {
            if (section.Name != SectionName)
            {
                continue;
            }

            foreach (var line in section.Data.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('|');
                list.Add(new PendingReturn(
                    Guid.Parse(parts[^3]),
                    int.Parse(parts[^2], CultureInfo.InvariantCulture),
                    int.Parse(parts[^1], CultureInfo.InvariantCulture)));
            }
        }

        return list;
    }

    /// <summary>Replaces the entries of a record.</summary>
    public static CharacterRecord With(CharacterRecord record, IReadOnlyList<PendingReturn> list)
    {
        var sections = record.State.Sections.RemoveAll(section => section.Name == SectionName);
        if (list.Count == 0 && sections.Length == record.State.Sections.Length)
        {
            return record;
        }

        if (list.Count > 0)
        {
            var data = string.Join('\n', list.Select(entry => string.Create(
                CultureInfo.InvariantCulture,
                $"{entry.Item:D}|{entry.Amount}|{entry.MaxStack}")));
            sections = sections.Add(new ModuleSaveSection(SectionName, ModuleSaveSection.FirstVersion, data));
        }

        // The row's version and timestamps belong to whoever writes the record, so only the document changes.
        return record with { State = record.State with { Sections = sections } };
    }

    /// <summary>Adds a dropped stack. Stacks of one item share a line, so the list stays as short as the bag.</summary>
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
