using CryBits.Contracts.Common;
using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Modules;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using Gum.Wireframe;
using Mining.Shared;

namespace Mining.Client;

public sealed class MiningClient : IClientModule
{
    /// <summary>The sound asset played when mining strikes an ore node.</summary>
    public static readonly AssetId StrikeSound = new(Guid.Parse("a1000000-0000-4000-8000-000000000001"));

    /// <summary>The sprite texture drawn above skilled miners.</summary>
    public static readonly AssetId PickaxeBadgeTexture = new(Guid.Parse("3732bc89-e2cd-5f79-813c-d848c966c29f"));

    private const string DefaultWindowMarkup =
        """
        {
          "name": "MiningWindow",
          "bindings": { "level": "mining.level" },
          "actions": { "mine": "mygame.mine" }
        }
        """;

    public void Configure(ClientBuilder client) => client
        .AddValue("mining.level", (MiningSkill skill) => skill.Level)
        .BindCommand(
            "mygame.mine",
            InputControl.E,
            input => new Mine(input.Target),
            when: input => input.TargetKind == EntityKind.Npc && input.TargetNpc == MiningContent.NodeDefinition)
        .HandleEvent<Mined>((mined, events) => events.Log(string.Format(
            CultureInfo.InvariantCulture,
            events.Text(new LocalizationKey("mining.mined")),
            events.NameOf(mined.Ore),
            mined.ExperienceGained,
            mined.Level)))
        .AddWidget("mining.progress_bar", context =>
        {
            var bar = new GraphicalUiElement
            {
                Name = $"MiningLevel_{context.ReadValue("mining.level") ?? "0"}",
            };
            return bar;
        })
        .AddEntityVisual<MiningSkill>("mining.pickaxe_badge", (skill, visual) =>
        {
            if (skill.Level > 0)
            {
                visual.DrawList.Add(new DrawSprite(
                    PickaxeBadgeTexture,
                    // World units: a tile is 1024.
                    new RectF(visual.Position.X - 256, visual.Position.Y - 1500, 512, 512),
                    null,
                    SceneLayers.Overlays,
                    YSort: visual.Position.Y,
                    new Rgba(210, 175, 80, 255),
                    SpriteFlip.None));
            }
        })
        .AddSound("mining.strike", StrikeSound)
        .AddEventSound<Mined>("mining.mined_sound", _ => StrikeSound)
        .AddScreen("mining.window", "Screens/MiningWindow.json", DefaultWindowMarkup);
}
