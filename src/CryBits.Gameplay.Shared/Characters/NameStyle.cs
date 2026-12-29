using System.Text.Json.Nodes;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Gameplay.Shared.Components;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>What events changed about how a player's name is shown, for everyone to see.</summary>
/// <param name="Title">The key of the words under the name, or empty for none.</param>
/// <param name="Color">The colour as <c>0xFFRRGGBB</c>, or zero for the usual one.</param>
[Component("rpg.name_style", Saved = true, Version = 1, SeenBy = Audience.Everyone, EveryPlayer = true)]
public readonly record struct NameStyle(FixedString64 Title, uint Color) : ISavedForm<NameStyle>
{
    /// <inheritdoc />
    public static string Save(in NameStyle value, in SaveScope scope) =>
        new JsonObject { ["title"] = value.Title.ToString() ?? string.Empty, ["color"] = value.Color }.ToJsonString();

    /// <inheritdoc />
    public static NameStyle Load(string data, NameStyle current, in SaveScope scope)
    {
        var saved = SavedJson.Object(data);
        return new NameStyle(
            FixedString64.From(SavedJson.Text(saved, "title")),
            SavedJson.Number<uint>(saved, "color")
        );
    }
}
