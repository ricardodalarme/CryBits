# W2-A — Immutable Definitions, Assets, Rules, Localization, Catalogs

**Branch:** `feat/w2-a-content-definitions` · **Worktree:** `.slim/worktrees/w2-a-content-definitions`

## Scope

Create the `CryBits.Content` project and its non-map model:

- `src/CryBits.Content/Definitions/**`
- `src/CryBits.Content/Assets/**`
- `src/CryBits.Content/Rules/**`
- `src/CryBits.Content/Localization/**`
- `src/CryBits.Content/Catalogs/**`
- `tests/CryBits.Content.Tests/Definitions/**`
- `tests/CryBits.Content.Tests/Assets/**`
- `tests/CryBits.Content.Tests/Rules/**`
- `tests/CryBits.Content.Tests/Localization/**`
- `tests/CryBits.Content.Tests/Catalogs/**`

The orchestrator creates the project skeleton and solution entries before the
lane starts. Do not edit the solution, props, packages, docs, or other projects.
`CryBits.Content` references only `CryBits.Core` (already wired).

## Rules

- Immutable `sealed record` definitions with `init` properties.
- `ImmutableArray<T>` for collections; `[]` for empty defaults.
- No serialization attributes, no file I/O, no JSON, no database, no logging.
- IDs are `ContentId<T>` (phantom typed). Assets are `AssetId`.
- No mutable dictionaries exposed. No `Guid.Empty` sentinels; use nullable
  `ContentId<T>?`/`AssetId?` for optional references.
- All arithmetic is integer.

## Localization

- `LocalizationKey(string Value)` readonly record struct with `Empty`,
  `IsEmpty`, `ToString`.
- `LocalizationCatalog(string Locale, ImmutableDictionary<LocalizationKey, string> Entries)`
  with `Get`, `TryGet`, `Contains`, `Count`.
- `LocalizationSet(ImmutableDictionary<string, LocalizationCatalog> Locales, string FallbackLocale)`
  with `Get(LocalizationKey)`, `Get(LocalizationKey, string locale)`,
  `TryGet`, `HasKey`. Fallback order: requested locale → fallback locale →
  key string. Missing keys are reported by validation, not silently hidden.

## Definitions

Base:

```csharp
public abstract record Definition<T> where T : Definition<T>
{
    public required ContentId<T> Id { get; init; }
    public required LocalizationKey Name { get; init; }
    public LocalizationKey? Description { get; init; }
}
```

Types:

- `StatBlock` readonly record struct: `Strength`, `Endurance`,
  `Intelligence`, `Agility`, `Will` (ints). `Zero`.
- `Vitals` readonly record struct: `Hp`, `Mp`, `MaxHp`, `MaxMp`.
- `Gender` flags enum: `Male = 1`, `Female = 2`, `Unisex = Male | Female`.
- `ItemKind`: `Consumable`, `Equipment`, `Currency`, `Material`, `Quest`.
- `EquipmentSlot`: `Weapon`, `Armor`, `Helmet`, `Shield`, `Boots`, `Accessory`.
- `AttributeKind`: `Strength`, `Endurance`, `Intelligence`, `Agility`, `Will`.
- `VitalKind`: `Hp`, `Mp`.
- `NpcBehavior`: `Idle`, `Wander`, `Aggressive`, `Flee`.
- `AttributeModifier(AttributeKind Kind, int Amount)`.
- `PotionEffect(VitalKind Vital, int Amount, int DurationTicks)`.
- `LootEntry(ContentId<ItemDefinition> Item, int ChancePerMille, int MinAmount, int MaxAmount)`.
- `ItemStackDefinition(ContentId<ItemDefinition> Item, int Amount)`.
- `ClassDefinition`: `AssetId Sprite`, `Gender AllowedGenders`, `StatBlock BaseStats`,
  `Vitals BaseVitals`, `ImmutableArray<ItemStackDefinition> StartingItems`,
  `MapId StartMap`, `TilePosition StartPosition`, `Direction StartDirection`.
- `ItemDefinition`: `AssetId Icon`, `ItemKind Kind`, `bool Stackable`,
  `int MaxStack`, `EquipmentSlot? EquipSlot`,
  `ContentId<ClassDefinition>? RequiredClass`, `int Price`,
  `ImmutableArray<AttributeModifier> Modifiers`,
  `ImmutableArray<PotionEffect> PotionEffects`.
- `NpcDefinition`: `AssetId Sprite`, `NpcBehavior Behavior`, `StatBlock Stats`,
  `Vitals Vitals`, `int AggroRangeTiles`, `int MovementSpeed`,
  `ImmutableArray<LootEntry> Drops`, `ContentId<ShopDefinition>? Shop`,
  `int RespawnSeconds`.
- `ShopItem(ContentId<ItemDefinition> Item, int BuyPrice, int SellPrice)`.
- `ShopDefinition`: `ImmutableArray<ShopItem> Items`.
- `TilesetTile(int Index, int SourceX, int SourceY, int Width, int Height,
  bool Blocked, TileFlags Flags)`.
- `TilesetDefinition`: `AssetId Texture`, `int TileWidth`, `int TileHeight`,
  `ImmutableArray<TilesetTile> Tiles`. `TilesetTile.Index` must be unique;
  W2-D validates it. Animated tiles resolve frames from the asset descriptor,
  not from a per-tile sequence in schema v1.

`TileFlags` is pre-existing in `CryBits.Content.Maps` and owned by the
orchestrator. Do not recreate or edit it.

## Assets

- `AssetKind`: `Texture`, `SpriteSheet`, `Animation`, `Font`, `Sound`, `Music`,
  `UiAtlas`.
- `AnimationFrame(int X, int Y, int Width, int Height, int DurationTicks)`.
- `AssetDescriptor(AssetId Id, AssetKind Kind, ContentHash ContentHash,
  int Width, int Height, int PivotX, int PivotY, int AtlasPage,
  ImmutableArray<AnimationFrame> Frames)`.
- `AssetCatalog`: immutable lookup by `AssetId`; `Get`, `TryGet`, `All`
  (sorted by ID), `Count`. Validate unique IDs.

## Game rules

All integer tunables, no formulas as delegates:

- `MovementRules(int WalkUnitsPerTick, int RunUnitsPerTick, int DiagonalCostNumerator, int DiagonalCostDenominator)`
- `CombatRules(int BaseDamage, int DefenseScale, int CriticalChancePerMille,
  int CriticalMultiplierPerMille, int AttackCooldownTicks, int AttackRangeTiles)`
- `VitalsRules(int RegenIntervalTicks, int HpPerRegen, int MpPerRegen)`
- `ProgressionRules(int BaseExperience, int ExperienceGrowthPerMille,
  int MaxLevel, int StatPointsPerLevel, int PartySharePercent)`
- `LootRules(int GlobalChanceMultiplierPerMille)`
- `ShopRules(int BuyMultiplierPerMille, int SellMultiplierPerMille)`
- `GameRules(MovementRules Movement, CombatRules Combat, VitalsRules Vitals,
  ProgressionRules Progression, LootRules Loot, ShopRules Shops)` with a
  documented `Default` instance.

Validate ranges in constructors or `Validate` methods; throw
`ArgumentOutOfRangeException` for impossible values.

## Catalogs

- `DefinitionCatalog<T>` where `T : Definition<T>`:
  - constructor accepts `IEnumerable<T>`, rejects duplicate IDs, stores an
    immutable sorted-by-ID array and a lookup dictionary.
  - `Get(ContentId<T>)`, `TryGet`, `All` (`ReadOnlySpan<T>` or
    `IReadOnlyList<T>`), `Count`.
- `DefinitionSet` with `Classes`, `Items`, `Npcs`, `Shops`, `Tilesets`
  catalogs and a static `Empty`.
- `CatalogBuilder` helpers are optional but must stay immutable at the boundary.

## Tests

- Definition construction and immutability.
- Catalog lookup, duplicate rejection, deterministic sorted iteration.
- Optional references accept null and reject `Guid.Empty` where relevant.
- Localization fallback and missing-key behavior.
- Asset catalog lookup and animation metadata.
- Game rule defaults and range validation.

## Acceptance

```bash
dotnet build src/CryBits.Content/CryBits.Content.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add typed definitions and asset metadata`
2. `feat(content): add game rules and localization`
3. `feat(content): add immutable definition catalogs`

Each body references `Refs: W2-A`.
