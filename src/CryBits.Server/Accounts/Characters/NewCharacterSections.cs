using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using ModuleSaveSection = CryBits.Persistence.Models.ModuleSaveSection;

namespace CryBits.Server.Accounts.Characters;

/// <summary>The sections a character that was never in a world is created with.</summary>
internal static class NewCharacterSections
{
    public static ImmutableArray<ModuleSaveSection> Create(int level, VitalPools vitals, ContentId<LookDefinition> look)
    {
        // A new character has spent nothing on content-defined stats, so no content is needed to write it.
        var scope = new SaveScope(ContentSnapshot.Empty, Tick.Zero);
        return
        [
            Section<ProgressionState>(
                ProgressionState.Save(new ProgressionState(0, level, 0, 0, 0, 0, 0, 0), in scope)
            ),
            Section<VitalPools>(Encoding.UTF8.GetString(new ModuleData().Write(in vitals, Tick.Zero))),
            Section<Appearance>(Appearance.Save(new Appearance(default, 0, 0, 0, 0, look), in scope)),
        ];
    }

    private static ModuleSaveSection Section<T>(string data)
    {
        var declared = typeof(T).GetCustomAttribute<ComponentAttribute>()!;
        return new ModuleSaveSection(declared.Name, declared.Version, data);
    }
}
