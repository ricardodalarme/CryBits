using CryBits.Core.Math;

namespace CryBits.Rendering.Map;

/// <summary>What a mark stands for. Each kind has its own shape; a later kind is drawn over an earlier one.</summary>
public enum MinimapMarkKind
{
    /// <summary>A monster.</summary>
    Enemy,

    /// <summary>A boss.</summary>
    Boss,

    /// <summary>A friendly character with nothing more specific to show.</summary>
    Friendly,

    /// <summary>A shopkeeper.</summary>
    Shop,

    /// <summary>A character with a quest to offer.</summary>
    QuestOffer,

    /// <summary>A character a quest can be handed in to.</summary>
    QuestReady,

    /// <summary>Where the player died.</summary>
    Death,

    /// <summary>The mark the player put down.</summary>
    Own,

    /// <summary>Another member of the party.</summary>
    Party,
}

/// <summary>One mark at a world position.</summary>
/// <param name="Kind">What it stands for.</param>
/// <param name="Position">Where it is.</param>
public readonly record struct MinimapMark(MinimapMarkKind Kind, WorldPosition Position)
{
    /// <summary>Whether it stays on the minimap's edge, pointing the way, when it is out of view.</summary>
    public bool PointsTheWay => Kind is MinimapMarkKind.Party or MinimapMarkKind.Own
        or MinimapMarkKind.Death or MinimapMarkKind.QuestReady;
}
