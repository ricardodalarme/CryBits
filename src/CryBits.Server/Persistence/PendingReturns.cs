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
    public const string SectionName = "crybits.pending-returns";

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
                    parts[0],
                    Guid.Parse(parts[1]),
                    int.Parse(parts[2], CultureInfo.InvariantCulture),
                    int.Parse(parts[3], CultureInfo.InvariantCulture)));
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
                $"{entry.Id}|{entry.Item:D}|{entry.Amount}|{entry.MaxStack}")));
            sections = sections.Add(new ModuleSaveSection(SectionName, ModuleSaveSection.FirstVersion, data));
        }

        // The row's version and timestamps belong to whoever writes the record, so only the document changes.
        return record with { State = record.State with { Sections = sections } };
    }

    /// <summary>Adds one entry.</summary>
    public static CharacterRecord Add(CharacterRecord record, PendingReturn entry) =>
        With(record, [.. Read(record), entry]);

    /// <summary>Removes one entry.</summary>
    public static CharacterRecord Remove(CharacterRecord record, string id) =>
        With(record, [.. Read(record).Where(entry => entry.Id != id)]);
}

/// <summary>One dropped stack that may have to be returned.</summary>
/// <param name="Id">Unique across server runs, unlike ground keys and ticks.</param>
/// <param name="Item">The item definition.</param>
/// <param name="Amount">The stack amount.</param>
/// <param name="MaxStack">The stacking limit when it was dropped.</param>
internal readonly record struct PendingReturn(string Id, Guid Item, int Amount, int MaxStack);
