using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Characters;

/// <summary>Builds and keeps the look of a player character.</summary>
public static class CharacterAppearance
{
    /// <summary>The default appearance of a fresh character of a class.</summary>
    /// <param name="characterClass">The character class.</param>
    /// <returns>The class sprite with neutral look values.</returns>
    public static Appearance Default(ClassDefinition characterClass)
    {
        ArgumentNullException.ThrowIfNull(characterClass);
        return new Appearance(characterClass.Sprite, Palette: 0, Gender: 0, Hair: 0, Body: 0);
    }

    /// <summary>Clears a saved look the current class no longer offers.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="handle">The character entity.</param>
    /// <param name="characterClass">The class the character entered as.</param>
    public static void KeepClassLook(World world, EntityHandle handle, ClassDefinition characterClass)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(characterClass);

        var look = world.Read<Appearance>(handle).Look;
        if (!look.IsEmpty && !characterClass.Looks.IsEmpty && !characterClass.TryGetLook(look.Value, out _))
        {
            using var write = world.Write<Appearance>(handle);
            write.Value = write.Value with { Look = characterClass.Looks[0].Id };
        }
    }
}
