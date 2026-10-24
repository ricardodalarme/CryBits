using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// The audience a chat line belongs to, mirrored for the UI model.
/// </summary>
/// <remarks>
/// The numeric values mirror <c>CryBits.Client.Runtime.Events.ChatChannel</c> so the client adapter maps
/// with a checked cast, and <see cref="CryBits.UI"/> stays free of a client-runtime reference. Values are
/// wire-adjacent: never renumber, only append.
/// </remarks>
public enum HudChatChannel : byte
{
    /// <summary>Players near the sender.</summary>
    Local = 0,

    /// <summary>Every connected player.</summary>
    Global = 1,

    /// <summary>The sender's party.</summary>
    Party = 2,

    /// <summary>The sender's trade session.</summary>
    Trade = 3,

    /// <summary>A private message.</summary>
    Private = 4,

    /// <summary>A server-authored notice.</summary>
    System = 5,
}

/// <summary>
/// The local player's health and mana as the HUD sees them.
/// </summary>
/// <remarks>
/// The maxima travel with the currents because equipment and level change them. The per-mille helpers are
/// the bar fill contract: a view never divides by a maximum that could be stale.
/// </remarks>
/// <param name="Hp">The current health.</param>
/// <param name="Mp">The current mana.</param>
/// <param name="MaxHp">The maximum health; zero means no capacity yet.</param>
/// <param name="MaxMp">The maximum mana; zero means no capacity yet.</param>
public readonly record struct HudVitals(int Hp, int Mp, int MaxHp, int MaxMp)
{
    /// <summary>No replicated vitals yet.</summary>
    public static readonly HudVitals Empty = default;

    /// <summary>The health fill in <c>0..1000</c>.</summary>
    public int HealthPermille => Permille(Hp, MaxHp);

    /// <summary>The mana fill in <c>0..1000</c>.</summary>
    public int ManaPermille => Permille(Mp, MaxMp);

    private static int Permille(int value, int maximum) =>
        maximum <= 0 ? 0 : (int)Math.Clamp((long)value * 1000 / maximum, 0, 1000);
}

/// <summary>
/// One hotbar slot as the HUD sees it.
/// </summary>
/// <param name="Slot">The zero-based slot index.</param>
/// <param name="Item">The item the slot holds, or <see cref="ContentId{T}.Empty"/>.</param>
/// <param name="Label">The resolved display label, or empty when the slot is empty.</param>
/// <param name="Amount">The stack size; zero for an empty slot.</param>
public readonly record struct HudHotbarSlot(
    int Slot,
    ContentId<ItemDefinition> Item,
    string Label,
    int Amount)
{
    /// <summary>Returns whether the slot holds nothing.</summary>
    public bool IsEmpty => Item.IsEmpty || Amount <= 0;
}

/// <summary>
/// One chat line as the HUD sees it.
/// </summary>
/// <remarks>
/// The sender is a display name resolved by the client adapter, never a wire alias: the line outlives
/// the entity alias that produced it.
/// </remarks>
/// <param name="Sequence">The monotonic line sequence, used to order and to deduplicate.</param>
/// <param name="Channel">The audience.</param>
/// <param name="Sender">The sender display name, or empty for a system notice.</param>
/// <param name="Message">The message text.</param>
public readonly record struct HudChatLine(
    long Sequence,
    HudChatChannel Channel,
    string Sender,
    string Message);

/// <summary>
/// The typed view state a HUD binder consumes.
/// </summary>
/// <remarks>
/// <para>
/// The state is immutable and toolkit-free. The client adapter builds one per drained event batch; the
/// binder turns it into a <see cref="HudFrame"/>; a view adapter paints that frame. Nothing in the chain
/// reads a protocol type or a simulation type.
/// </para>
/// <para>
/// Arrays are expected to be initialized; a default array reads as empty so a partially built design-time
/// state still binds.
/// </para>
/// </remarks>
public sealed record HudViewState
{
    /// <summary>An empty state: no name, no vitals, no chat.</summary>
    public static readonly HudViewState Empty = new();

    /// <summary>The local player's display name.</summary>
    public string PlayerName { get; init; } = string.Empty;

    /// <summary>The local player's level.</summary>
    public int Level { get; init; } = 1;

    /// <summary>The local player's vitals.</summary>
    public HudVitals Vitals { get; init; }

    /// <summary>The experience fill in <c>0..1000</c>.</summary>
    public int ExperiencePermille { get; init; }

    /// <summary>Whether the local player is alive.</summary>
    public bool IsAlive { get; init; } = true;

    /// <summary>The selected target's display name, or empty when nothing is targeted.</summary>
    public string TargetName { get; init; } = string.Empty;

    /// <summary>The number of chat lines the player has not read.</summary>
    public int UnreadChatCount { get; init; }

    /// <summary>The hotbar slots in slot order.</summary>
    public ImmutableArray<HudHotbarSlot> Hotbar { get; init; } = [];

    /// <summary>The chat history, oldest first.</summary>
    public ImmutableArray<HudChatLine> Chat { get; init; } = [];

    /// <summary>The hotbar slots, normalizing an uninitialized array to an empty one.</summary>
    internal ImmutableArray<HudHotbarSlot> SafeHotbar =>
        Hotbar.IsDefault ? [] : Hotbar;

    /// <summary>The chat history, normalizing an uninitialized array to an empty one.</summary>
    internal ImmutableArray<HudChatLine> SafeChat =>
        Chat.IsDefault ? [] : Chat;

    /// <summary>Compares the render-relevant content of two states.</summary>
    /// <param name="other">The state to compare against.</param>
    /// <returns><see langword="true"/> when every value and every collection entry is equal.</returns>
    /// <remarks>
    /// The default record equality compares the <see cref="ImmutableArray{T}"/> fields by reference, which
    /// makes two structurally identical states unequal whenever one side was rebuilt. The client event
    /// adapter uses this method to return the existing state for an idle frame, so pumping does not churn the
    /// visual tree.
    /// </remarks>
    public bool ContentEquals(HudViewState? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return string.Equals(PlayerName, other.PlayerName, StringComparison.Ordinal)
            && Level == other.Level
            && Vitals == other.Vitals
            && ExperiencePermille == other.ExperiencePermille
            && IsAlive == other.IsAlive
            && string.Equals(TargetName, other.TargetName, StringComparison.Ordinal)
            && UnreadChatCount == other.UnreadChatCount
            && SafeHotbar.SequenceEqual(other.SafeHotbar)
            && SafeChat.SequenceEqual(other.SafeChat);
    }
}
