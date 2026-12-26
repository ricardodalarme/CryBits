using CryBits.Content.Rules;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's rules section into a <see cref="GameRules"/> value.
/// </summary>
/// <remarks>
/// The field order is fixed and mirrors <c>ContentSectionWriters.WriteRules</c>. The nested rule types
/// validate their own ranges, so an out-of-range tunable surfaces as a malformed section instead of a
/// rule set the simulation would misinterpret.
/// </remarks>
internal static class RulesSectionReader
{
    private const uint RulesMagic = 0x4C555243; // "CRUL"

    /// <summary>Decodes the rules section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded rule set.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical rules section.</exception>
    internal static GameRules Read(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(RulesMagic, "rules");

        var movement = new MovementRules(
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
        var combat = new CombatRules(
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
        var damageFormula = reader.ReadString();
        combat = combat with
        {
            DamageFormula = damageFormula.Length > 0 ? damageFormula : null,
            EnableAccuracy = reader.ReadBool(),
            BaseHitChancePerMille = reader.ReadInt32(),
            EnableDodge = reader.ReadBool(),
            DodgePerAgilityPerMille = reader.ReadInt32(),
            EnableBlock = reader.ReadBool(),
            BlockChancePerMille = reader.ReadInt32(),
            BlockReductionPerMille = reader.ReadInt32(),
            RandomSpreadPerMille = reader.ReadInt32(),
            BackAttackBonusPerMille = reader.ReadInt32(),
            LevelDifferenceScalePerMille = reader.ReadInt32(),
            MinimumDamage = reader.ReadInt32(),
            ArmorPenetrationPerMille = reader.ReadInt32(),
        };

        var vitals = new VitalsRules(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        var progression = new ProgressionRules(
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32())
        {
            LevelDifferenceScalePercent = reader.ReadInt32(),
            ExperienceBonusPerMille = reader.ReadInt32(),
            PartyBonusPerMemberPerMille = reader.ReadInt32(),
        };
        var loot = new LootRules(reader.ReadInt32());
        var shops = new ShopRules(reader.ReadInt32(), reader.ReadInt32());

        var tileSize = reader.ReadInt32();
        var fairPlay = new FairPlayRules
        {
            PlayersCanFight = reader.ReadBool(),
            PartyCanHurt = reader.ReadBool(),
            ProtectedBelowLevel = reader.ReadInt32(),
            ProtectionSeconds = reader.ReadInt32(),
            CombatSeconds = reader.ReadInt32(),
            LootOwnerSeconds = reader.ReadInt32(),
            DropOwnerSeconds = reader.ReadInt32(),
            GroundSeconds = reader.ReadInt32(),
            MaxGroundItems = reader.ReadInt32(),
            PlayerCombatSeconds = reader.ReadInt32(),
            LingerInCombat = reader.ReadBool(),
            TradeInCombat = reader.ReadBool(),
            EquipInCombat = reader.ReadBool(),
            UseItemsInCombat = reader.ReadBool(),
            TeleportInCombat = reader.ReadBool(),
            RegenInCombat = reader.ReadBool(),
            MaxLevelDifference = reader.ReadInt32(),
            PlayerDamagePercent = reader.ReadInt32(),
            ProtectWhileBusy = reader.ReadBool(),
        };

        var clock = new ClockRules
        {
            DayMinutes = reader.ReadInt32(),
            StartHour = reader.ReadInt32(),
            DawnHour = reader.ReadInt32(),
            DuskHour = reader.ReadInt32(),
            NightDarkness = reader.ReadInt32(),
        };

        var death = new DeathRules
        {
            ExperiencePercent = reader.ReadInt32(),
            RespawnSeconds = reader.ReadInt32(),
            ProtectedBelowLevel = reader.ReadInt32(),
        };

        var map = new MapRules(reader.ReadBool());
        var sizes = new SizeRules
        {
            BagSlots = reader.ReadInt32(),
            HotbarSlots = reader.ReadInt32(),
            QuestSlots = reader.ReadInt32(),
        };

        reader.EnsureEnd();
        return new GameRules(movement, combat, vitals, progression, loot, shops) { TileSize = tileSize, FairPlay = fairPlay, Clock = clock, Death = death, Map = map, Sizes = sizes };
    }
}
