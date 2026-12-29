using System.Globalization;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Modules;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using Mining.Shared;

namespace Mining.Client;

/// <summary>The module's own client event, for any window or sound of the game to match on.</summary>
public sealed record OreMined : ClientEvent
{
    /// <summary>The ore that was mined.</summary>
    public required ContentId<OreDefinition> Ore { get; init; }

    /// <summary>The experience one swing gave.</summary>
    public int Amount { get; init; }
}

public sealed class MiningClient : IClientModule
{
    /// <summary>The sound asset played when mining strikes an ore node.</summary>
    public static readonly AssetId StrikeSound = new(Guid.Parse("a1000000-0000-4000-8000-000000000001"));

    /// <summary>The sprite texture drawn above skilled miners.</summary>
    public static readonly AssetId PickaxeBadgeTexture = new(Guid.Parse("3732bc89-e2cd-5f79-813c-d848c966c29f"));

    public void Configure(ClientBuilder client) =>
        client
            .AddState(static () => new MiningState())
            .AddInputAction("mygame.mining_window", InputControl.U)
            .AddWindow("mygame.mining", context => new MiningWindow(context))
            .AddValue("mining.level", (MiningSkill skill) => skill.Level)
            .BindCommand(
                "mygame.mine",
                InputControl.E,
                input => new Mine(input.Target),
                when: input => input.TargetKind == EntityKind.Npc && input.TargetNpc == MiningContent.NodeDefinition
            )
            .HandleEvent<Mined>(
                (mined, events) =>
                {
                    events.Publish(new OreMined { Ore = mined.Ore, Amount = mined.ExperienceGained });
                    events.Log(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            events.Text(new LocalizationKey("mining.mined")),
                            events.NameOf(mined.Ore),
                            mined.ExperienceGained,
                            mined.Level
                        )
                    );
                }
            )
            .AddEntityVisual<MiningSkill>("mining.pickaxe_badge", (skill, visual) =>
            {
                if (skill.Level > 0)
                {
                    visual.DrawList.Add(
                        new DrawSprite(
                            PickaxeBadgeTexture,
                            // World units: a tile is 1024.
                            new RectF(visual.Position.X - 256, visual.Position.Y - 1500, 512, 512),
                            null,
                            SceneLayers.Overlays,
                            YSort: visual.Position.Y,
                            new Rgba(210, 175, 80, 255),
                            SpriteFlip.None
                        )
                    );
                }
            })
            .AddEventSound<Mined>("mining.mined_sound", _ => StrikeSound)
            .HandleClientEvent<OreMined>(
                (_, context) =>
                {
                    context.State<MiningState>().Mined++;
                    context.Changed();
                }
            );
}
