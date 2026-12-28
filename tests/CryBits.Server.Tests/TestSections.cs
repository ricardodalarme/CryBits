using System.Text;
using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts.Characters;
using ModuleSaveSection = CryBits.Persistence.Models.ModuleSaveSection;

namespace CryBits.Server.Tests;

/// <summary>What the persistence manager hands a session for one loaded record.</summary>
internal static class TestSpawns
{
    public static CharacterSpawnRequest Spawn(CharacterRecord record, EntityKey? key = null) =>
        new(record, key ?? new EntityKey(record.Id), AccessLevel: 0);
}

/// <summary>Reads and writes the saved sections a test cares about.</summary>
internal static class TestSections
{
    public static ModuleSaveSection VitalsSection(VitalPools vitals) =>
        new("rpg.vitals", 1, Encoding.UTF8.GetString(new ModuleData().Write(in vitals, Tick.Zero)));

    public static ModuleSaveSection ProgressionSection(ProgressionState progression)
    {
        var scope = new SaveScope(ContentSnapshot.Empty, Tick.Zero);
        return new("rpg.progression", 1, ProgressionState.Save(in progression, in scope));
    }

    extension(CharacterState state)
    {
        public VitalPools Vitals
        {
            get
            {
                Assert.True(
                    new ModuleData().TryRead<VitalPools>(
                        Encoding.UTF8.GetBytes(state.Data("rpg.vitals")),
                        Tick.Zero,
                        out var vitals
                    )
                );
                return vitals;
            }
        }

        public long Experience => (long)JsonNode.Parse(state.Data("rpg.progression"))!["experience"]!;

        public Guid? LookId => (Guid?)JsonNode.Parse(state.Data("rpg.appearance"))!["look"];

        public string Data(string name) => state.Sections.Single(section => section.Name == name).Data;

        /// <summary>The state with one section added or replaced.</summary>
        public CharacterState With(ModuleSaveSection section) =>
            state with
            {
                Sections = [.. state.Sections.Where(old => old.Name != section.Name), section],
            };

        public CharacterState WithLook(Guid look) =>
            state.With(new ModuleSaveSection("rpg.appearance", 1, $$"""{"look":"{{look}}"}"""));
    }
}
