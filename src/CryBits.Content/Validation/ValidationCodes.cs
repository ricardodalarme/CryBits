namespace CryBits.Content.Validation;

/// <summary>
/// The stable diagnostic codes reported by <see cref="ContentValidator"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every code has the <c>content.&lt;area&gt;.&lt;rule&gt;</c> shape. The text is part of the tooling and
/// editor contract and must never change once published; only the human-readable message may be
/// reworded.
/// </para>
/// <para>
/// Areas group the rules that produce them: <c>identity</c> for schema and identity invariants,
/// <c>reference</c> for cross-catalog references, <c>map</c> for map manifest consistency,
/// <c>spatial</c> for map geometry, <c>gameplay</c> for balance limits, <c>asset</c> for asset
/// metadata, and <c>localization</c> for text keys.
/// </para>
/// </remarks>
public static class ValidationCodes
{
    /// <summary>A definition or map has no display-name localization key.</summary>
    public const string MissingName = "content.identity.missing-name";

    /// <summary>A required identity is <c>Guid.Empty</c>.</summary>
    public const string MissingId = "content.identity.empty-id";

    /// <summary>Two entries of one catalog share an identity.</summary>
    public const string DuplicateId = "content.identity.duplicate-id";

    /// <summary>Two tiles of one tileset share a tile index.</summary>
    public const string DuplicateTilesetIndex = "content.identity.duplicate-tileset-index";

    /// <summary>An autotile rule has an empty or duplicate name, or the wrong number of tiles.</summary>
    public const string InvalidAutotile = "content.identity.invalid-autotile";

    /// <summary>A look has no layers, repeats an identity, or a layer does not declare its sheet.</summary>
    public const string InvalidLook = "content.identity.invalid-look";

    /// <summary>An autotile rule references a tile index the tileset does not define.</summary>
    public const string MissingAutotileTile = "content.reference.missing-autotile-tile";

    /// <summary>An enum field holds a value that the enum does not define.</summary>
    public const string UndefinedEnum = "content.identity.undefined-enum";

    /// <summary>A numeric limit is outside its required range.</summary>
    public const string InvalidLimit = "content.identity.invalid-limit";

    /// <summary>A referenced item does not exist in the item catalog.</summary>
    public const string MissingItem = "content.reference.missing-item";

    /// <summary>A class starting item does not exist in the item catalog.</summary>
    public const string MissingStartItem = "content.reference.missing-start-item";

    /// <summary>A required class reference does not exist in the class catalog.</summary>
    public const string MissingClass = "content.reference.missing-class";

    /// <summary>A map NPC placement references an NPC that does not exist.</summary>
    public const string MissingNpc = "content.reference.missing-npc";

    /// <summary>An NPC names a conversation that does not exist.</summary>
    public const string MissingDialogue = "content.reference.missing-dialogue";

    /// <summary>A quest is named that does not exist.</summary>
    public const string MissingQuest = "content.reference.missing-quest";

    /// <summary>An effect type is not one the content model knows.</summary>
    public const string UnknownEffect = "content.identity.unknown-effect";

    /// <summary>A condition names something that does not exist or holds a formula that cannot be read.</summary>
    public const string InvalidCondition = "content.gameplay.invalid-condition";

    /// <summary>An item effect has a field value outside its meaningful range.</summary>
    public const string InvalidEffect = "content.gameplay.invalid-effect";

    /// <summary>A dialogue has no nodes, repeats a key, has too many choices or jumps nowhere.</summary>
    public const string InvalidDialogue = "content.gameplay.invalid-dialogue";

    /// <summary>A map event or its placement cannot work.</summary>
    public const string InvalidEvent = "content.gameplay.invalid-event";

    /// <summary>A reward meant for one player could be taken by two.</summary>
    public const string UnsafeSharedReward = "content.gameplay.unsafe-shared-reward";

    /// <summary>A page that holds the player repeats with no way out.</summary>
    public const string EndlessScene = "content.gameplay.endless-scene";

    /// <summary>A title is longer than what is drawn under a name.</summary>
    public const string LongTitle = "content.gameplay.long-title";

    /// <summary>A quest objective is malformed or there are too many.</summary>
    public const string InvalidQuest = "content.gameplay.invalid-quest";

    /// <summary>An NPC shop reference does not exist in the shop catalog.</summary>
    public const string MissingShop = "content.reference.missing-shop";

    /// <summary>A map reference does not exist in the map catalog.</summary>
    public const string MissingMap = "content.reference.missing-map";

    /// <summary>A module definition names an id that does not exist.</summary>
    public const string MissingModuleReference = "content.reference.missing-module-reference";

    /// <summary>A module definition breaks its own rules.</summary>
    public const string InvalidModuleDefinition = "content.module.invalid-definition";

    /// <summary>An asset reference does not exist in the asset catalog.</summary>
    public const string MissingAsset = "content.reference.missing-asset";

    /// <summary>A map's tile layers break the layer rules, or a chunk paints a layer the map does not have.</summary>
    public const string InvalidMapLayers = "content.map.invalid-layers";

    /// <summary>Slot 0 of a map palette is not the empty cell.</summary>
    public const string InvalidPaletteSlotZero = "content.map.invalid-empty-slot";

    /// <summary>A tile layer asset index does not address the map's asset palette.</summary>
    public const string InvalidPaletteIndex = "content.reference.invalid-palette-index";

    /// <summary>A map chunk manifest and its chunk payloads disagree.</summary>
    public const string InvalidManifest = "content.map.invalid-manifest";

    /// <summary>A map has no usable tile bounds.</summary>
    public const string EmptyBounds = "content.spatial.empty-bounds";

    /// <summary>A map bounds rectangle cannot be represented on the 32-bit chunk grid.</summary>
    public const string InvalidBounds = "content.spatial.invalid-bounds";

    /// <summary>A spawn, NPC placement, warp source, or warp destination is outside the map bounds.</summary>
    public const string OutOfBounds = "content.spatial.out-of-bounds";

    /// <summary>A chunk coordinate lies outside the map's chunk bounds.</summary>
    public const string InvalidChunk = "content.spatial.invalid-chunk";

    /// <summary>A spawn, NPC placement, or warp destination lands on a blocked tile.</summary>
    public const string BlockedTile = "content.spatial.blocked-tile";

    /// <summary>A chunk tile attribute is outside the chunk or disagrees with its tile.</summary>
    public const string InvalidAttribute = "content.spatial.invalid-attribute";

    /// <summary>A stats, vitals, slot, category, damage type or rarity rule is broken.</summary>
    public const string InvalidDefinition = "content.gameplay.invalid-definition";

    /// <summary>A class starting item is invalid for the starting inventory.</summary>
    public const string InvalidStartingItem = "content.gameplay.invalid-starting-item";

    /// <summary>A class has a broken experience curve, level reward or class change setting.</summary>
    public const string InvalidClassGrowth = "content.gameplay.invalid-class-growth";

    /// <summary>An item max stack is not usable.</summary>
    public const string InvalidMaxStack = "content.gameplay.invalid-max-stack";

    /// <summary>An NPC loot chance is outside 0 through 1000 per mille.</summary>
    public const string InvalidLootChance = "content.gameplay.invalid-loot-chance";

    /// <summary>An NPC loot amount range is empty or non-positive.</summary>
    public const string InvalidLootRange = "content.gameplay.invalid-loot-range";

    /// <summary>A shop buy or sell price is invalid.</summary>
    public const string InvalidShopPrice = "content.gameplay.invalid-shop-price";

    /// <summary>A game rule tunable is outside its required range.</summary>
    public const string InvalidRules = "content.gameplay.invalid-rules";

    /// <summary>A tileset is cut into a different tile size than the game uses.</summary>
    public const string TilesetTileSize = "content.gameplay.tileset-tile-size";

    /// <summary>An asset descriptor has invalid metadata.</summary>
    public const string InvalidDescriptor = "content.asset.invalid-descriptor";

    /// <summary>An animation frame cannot be placed on its asset.</summary>
    public const string InvalidFrame = "content.asset.invalid-frame";

    /// <summary>An animated asset, or a tile marked animated, has no animation frames.</summary>
    public const string AnimatedWithoutFrames = "content.asset.animated-without-frames";

    /// <summary>A class starts on a map that is copied per party or player.</summary>
    public const string StartOnCopiedMap = "content.map.start-on-copy";

    /// <summary>A localization key referenced by content is missing from the fallback locale.</summary>
    public const string MissingKey = "content.localization.missing-key";

    /// <summary>A recipe gives back more of a material than it uses.</summary>
    public const string RecipeMakesItsMaterial = "content.gameplay.recipe-makes-its-material";

    /// <summary>A locale defines a key with empty text.</summary>
    public const string EmptyTranslation = "content.localization.empty-translation";

    /// <summary>Stairs that touch no bridge tile, so they lead nowhere.</summary>
    public const string StairsToNowhere = "content.spatial.stairs-to-nowhere";

    /// <summary>A bridge that no stairs touch, so nobody can walk onto it.</summary>
    public const string BridgeWithoutStairs = "content.spatial.bridge-without-stairs";
}
