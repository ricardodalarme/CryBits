using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Quests;

namespace CryBits.Gameplay.Shared.Tests.Quests;

/// <summary>Verifies the bounds, objective mapping, equality, and hashing of the quest log component.</summary>
public sealed class QuestLogTests
{
    private static readonly ContentId<QuestDefinition> FirstQuest = new(
        Guid.Parse("a1000000-0000-4000-8000-000000000001")
    );

    private static readonly ContentId<QuestDefinition> SecondQuest = new(
        Guid.Parse("a1000000-0000-4000-8000-000000000002")
    );

    /// <summary>The indexer and With reject a slot outside the log.</summary>
    [Fact]
    public void Slot_index_is_bounded()
    {
        var log = default(QuestLog);

        Assert.Equal(default, log[0]);
        Assert.Equal(default, log[QuestLog.Capacity - 1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => log[-1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => log[QuestLog.Capacity]);
        Assert.Throws<ArgumentOutOfRangeException>(() => log.With(-1, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => log.With(QuestLog.Capacity, default));
    }

    /// <summary>Objective indexing covers 0..3 and throws on any other index.</summary>
    [Fact]
    public void Objective_index_is_bounded_and_mapped()
    {
        var entry = new QuestEntry(FirstQuest, 1, 2, 3, 4, Done: false);

        Assert.Equal(1, entry.Kills(0));
        Assert.Equal(2, entry.Kills(1));
        Assert.Equal(3, entry.Kills(2));
        Assert.Equal(4, entry.Kills(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => entry.Kills(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => entry.Kills(4));

        Assert.Equal(9, entry.WithKills(0, 9).Kills0);
        Assert.Equal(9, entry.WithKills(1, 9).Kills1);
        Assert.Equal(9, entry.WithKills(2, 9).Kills2);
        Assert.Equal(9, entry.WithKills(3, 9).Kills3);
        Assert.Throws<ArgumentOutOfRangeException>(() => entry.WithKills(-1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => entry.WithKills(4, 1));
    }

    /// <summary>Equality and the hash cover every slot, not only the first one.</summary>
    [Fact]
    public void Equality_and_hash_cover_every_slot()
    {
        var first = default(QuestLog).With(0, new QuestEntry(FirstQuest, 1, 0, 0, 0, Done: false));
        var same = default(QuestLog).With(0, new QuestEntry(FirstQuest, 1, 0, 0, 0, Done: false));
        var lastSlot = default(QuestLog).With(
            QuestLog.Capacity - 1,
            new QuestEntry(SecondQuest, 0, 0, 0, 2, Done: true)
        );

        Assert.True(first == same);
        Assert.Equal(first.GetHashCode(), same.GetHashCode());
        Assert.False(first == lastSlot);
        Assert.NotEqual(first.GetHashCode(), lastSlot.GetHashCode());

        var laterChanged = lastSlot.With(QuestLog.Capacity - 1, lastSlot[QuestLog.Capacity - 1] with { Kills3 = 3 });
        Assert.NotEqual(lastSlot, laterChanged);
        Assert.NotEqual(lastSlot.GetHashCode(), laterChanged.GetHashCode());
    }
}
