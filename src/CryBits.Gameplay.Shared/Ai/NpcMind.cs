using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Ai;

/// <summary>How angry an NPC is at one foe.</summary>
/// <param name="Foe">Who hurt it, or <see cref="EntityHandle.None"/> for a free slot.</param>
/// <param name="Amount">How much.</param>
public readonly record struct ThreatEntry(EntityHandle Foe, int Amount);

/// <summary>What an NPC remembers between ticks while it follows its behaviour rules.</summary>
[Component("rpg.npc_mind")]
public readonly struct NpcMind : IEquatable<NpcMind>
{
    /// <summary>The most foes remembered at once.</summary>
    public const int ThreatCapacity = 6;

    /// <summary>The most players a boss remembers for its loot.</summary>
    public const int HarmerCapacity = 16;

    private readonly ThreatBuffer _threat;
    private readonly HarmerBuffer _harmers;
    private readonly int _harmerCount;
    private readonly ReadyBuffer _ready;

    // One bit per threat slot: that foe really hurt it, rather than only being pointed out.
    private readonly int _harmed;

    private NpcMind(
        ContentId<SpellDefinition> spell,
        EntityHandle spellTarget,
        int rule,
        int harmed,
        long returnBy,
        ThreatBuffer threat,
        ReadyBuffer ready,
        HarmerBuffer harmers,
        int harmerCount
    )
    {
        _harmers = harmers;
        _harmerCount = harmerCount;
        Spell = spell;
        SpellTarget = spellTarget;
        Rule = rule;
        _harmed = harmed;
        ReturnBy = returnBy;
        _threat = threat;
        _ready = ready;
    }

    /// <summary>An NPC with nothing on its mind.</summary>
    public static NpcMind Empty => new(default, EntityHandle.None, -1, 0, 0, EmptyThreat(), default, default, 0);

    /// <summary>The spell the current rule wants cast, or empty.</summary>
    public ContentId<SpellDefinition> Spell { get; }

    /// <summary>Who <see cref="Spell"/> is aimed at.</summary>
    public EntityHandle SpellTarget { get; }

    /// <summary>The position of the rule being followed, or -1.</summary>
    public int Rule { get; }

    /// <summary>Whether it gave up a fight and is walking back.</summary>
    public bool Returning => ReturnBy != 0;

    /// <summary>The tick it stops trying to get back, or zero when it is not walking back.</summary>
    public long ReturnBy { get; }

    /// <summary>The foes and how angry it is at each; free slots have no foe.</summary>
    public ReadOnlySpan<ThreatEntry> Threat => _threat.AsReadOnlySpan();

    /// <summary>The tick a rule can be used again.</summary>
    /// <param name="rule">The position of the rule.</param>
    public long ReadyAt(int rule) => _ready[rule];

    /// <summary>Returns a copy following a rule and wanting a spell.</summary>
    public NpcMind Following(int rule, ContentId<SpellDefinition> spell, EntityHandle spellTarget) =>
        new(spell, spellTarget, rule, _harmed, ReturnBy, _threat, _ready, _harmers, _harmerCount);

    /// <summary>Returns a copy in which a rule is skipped until a tick.</summary>
    public NpcMind Resting(int rule, long until)
    {
        var ready = _ready;
        ready[rule] = until;
        return new(Spell, SpellTarget, Rule, _harmed, ReturnBy, _threat, ready, _harmers, _harmerCount);
    }

    /// <summary>Forgets the waits of every rule.</summary>
    /// <returns>The mind with every rule ready.</returns>
    public NpcMind Rested() =>
        new(Spell, SpellTarget, Rule, _harmed, ReturnBy, _threat, default, _harmers, _harmerCount);

    /// <summary>Returns a copy that gave up every fight, or finished walking back.</summary>
    /// <param name="returnBy">The tick the walk back is abandoned, or zero when it is over.</param>
    public NpcMind GivingUp(long returnBy) =>
        new(default, EntityHandle.None, -1, 0, returnBy, EmptyThreat(), _ready, default, 0);

    /// <summary>Whether the foe in a slot of <see cref="Threat"/> has really hurt it.</summary>
    /// <param name="slot">The position in <see cref="Threat"/>.</param>
    public bool HarmedBy(int slot) => (_harmed & (1 << slot)) != 0;

    /// <summary>
    /// Returns a copy angrier at a foe. When every slot is taken the least feared is forgotten. An amount of
    /// zero points the foe out without counting as a blow.
    /// </summary>
    public NpcMind Angered(EntityHandle foe, int amount)
    {
        var threat = _threat;
        var slot = -1;
        for (var index = 0; index < ThreatCapacity; index++)
        {
            if (threat[index].Foe == foe)
            {
                slot = index;
                break;
            }

            if (slot < 0 || threat[index].Amount < threat[slot].Amount)
            {
                slot = index;
            }
        }

        var known = threat[slot].Foe == foe;
        var before = known ? threat[slot].Amount : 0;
        var harmed = known ? _harmed : _harmed & ~(1 << slot);
        if (amount > 0)
        {
            harmed |= 1 << slot;
        }

        threat[slot] = new ThreatEntry(foe, (int)Math.Min((long)before + Math.Max(amount, 1), int.MaxValue));
        return new(Spell, SpellTarget, Rule, harmed, ReturnBy, threat, _ready, _harmers, _harmerCount);
    }

    /// <summary>
    /// The players who hurt a boss since its last reset. Unlike <see cref="Threat"/>, dying or leaving does
    /// not remove them.
    /// </summary>
    public ReadOnlySpan<EntityKey> Harmers => _harmers.AsReadOnlySpan()[.._harmerCount];

    /// <summary>Returns a copy that remembers a player for the loot; a full list takes nobody new.</summary>
    public NpcMind Remembering(EntityKey player)
    {
        if (_harmerCount == HarmerCapacity || Harmers.Contains(player))
        {
            return this;
        }

        var harmers = _harmers;
        harmers[_harmerCount] = player;
        return new(Spell, SpellTarget, Rule, _harmed, ReturnBy, _threat, _ready, harmers, _harmerCount + 1);
    }

    /// <summary>Returns a copy that remembers nobody for the loot.</summary>
    public NpcMind ForgettingHarmers() => new(Spell, SpellTarget, Rule, _harmed, ReturnBy, _threat, _ready, default, 0);

    /// <summary>Returns a copy without one foe.</summary>
    public NpcMind Forgetting(EntityHandle foe)
    {
        var threat = _threat;
        var harmed = _harmed;
        for (var index = 0; index < ThreatCapacity; index++)
        {
            if (threat[index].Foe == foe)
            {
                threat[index] = new ThreatEntry(EntityHandle.None, 0);
                harmed &= ~(1 << index);
            }
        }

        return new(Spell, SpellTarget, Rule, harmed, ReturnBy, threat, _ready, _harmers, _harmerCount);
    }

    /// <inheritdoc />
    public bool Equals(NpcMind other) =>
        Spell == other.Spell
        && SpellTarget == other.SpellTarget
        && Rule == other.Rule
        && ReturnBy == other.ReturnBy
        && _harmed == other._harmed
        && Threat.SequenceEqual(other.Threat)
        && Harmers.SequenceEqual(other.Harmers)
        && ((ReadOnlySpan<long>)_ready).SequenceEqual(other._ready);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NpcMind other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Spell, SpellTarget, Rule, ReturnBy);

    /// <summary>Compares two minds.</summary>
    public static bool operator ==(NpcMind left, NpcMind right) => left.Equals(right);

    /// <summary>Compares two minds.</summary>
    public static bool operator !=(NpcMind left, NpcMind right) => !left.Equals(right);

    // A default handle is a real entity, so free slots say so.
    private static ThreatBuffer EmptyThreat()
    {
        var threat = default(ThreatBuffer);
        for (var index = 0; index < ThreatCapacity; index++)
        {
            threat[index] = new ThreatEntry(EntityHandle.None, 0);
        }

        return threat;
    }

    [InlineArray(ThreatCapacity)]
    [StructLayout(LayoutKind.Sequential)]
    private struct ThreatBuffer
    {
        private ThreatEntry _element0;

        public readonly ReadOnlySpan<ThreatEntry> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), ThreatCapacity);
    }

    [InlineArray(HarmerCapacity)]
    private struct HarmerBuffer
    {
        private EntityKey _element0;

        public readonly ReadOnlySpan<EntityKey> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), HarmerCapacity);
    }

    [InlineArray(BehaviorRule.MaxRules)]
    private struct ReadyBuffer
    {
        private long _element0;
    }
}
