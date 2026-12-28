using System.Text.Json.Nodes;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Gameplay.Shared.Components;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>What a player says about themself and what others may see. Only that player is told it.</summary>
/// <param name="About">A few words, or empty.</param>
/// <param name="HideLevel">Whether others may not see the level.</param>
/// <param name="HideEquipment">Whether others may not see what is worn.</param>
[Component("rpg.profile", Saved = true, Version = 1, SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly record struct ProfileCard(FixedString256 About, bool HideLevel, bool HideEquipment)
    : ISavedForm<ProfileCard>
{
    /// <summary>The most characters of the words about oneself.</summary>
    public const int MaxAbout = 120;

    /// <inheritdoc />
    public static string Save(in ProfileCard value, in SaveScope scope) =>
        new JsonObject
        {
            ["about"] = value.About.ToString() ?? string.Empty,
            ["hideLevel"] = value.HideLevel,
            ["hideEquipment"] = value.HideEquipment,
        }.ToJsonString();

    /// <inheritdoc />
    public static ProfileCard Load(string data, ProfileCard current, in SaveScope scope)
    {
        var saved = SavedJson.Object(data);
        return new ProfileCard(
            FixedString256.From(SavedJson.Text(saved, "about")),
            SavedJson.Flag(saved, "hideLevel"),
            SavedJson.Flag(saved, "hideEquipment")
        );
    }
}
