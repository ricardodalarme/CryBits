using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Settings;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.World;

/// <summary>The names, health bars, quest marks and rising numbers over the drawn characters.</summary>
internal sealed class WorldLabelLayer(WorldView view, int lineHeight)
{
    private readonly WorldLabels _labels = new(WorldView.FontPage, lineHeight);

    /// <summary>Whether ordinary hits under a twentieth of the target's health show no number.</summary>
    public bool HideSmallNumbers { get; set; }

    /// <summary>Forgets texts that have faded.</summary>
    public void Update(double seconds) => _labels.Update(seconds);

    /// <summary>Turns one event into rising text over the world.</summary>
    public void Show(in ClientEvent raised) =>
        Feedback.Show(_labels, raised, view.PlayerKey, view.Words, HideSmallNumbers && IsSmallHit(raised));

    /// <summary>Draws the name plates and floating numbers of one frame.</summary>
    public void Draw(CameraView camera, EntityKey player, int width, int height)
    {
        var ui = Display.InterfaceScale(width, height);
        var subjects = new List<LabelSubject>();
        foreach (var entity in view.Replica.Entities)
        {
            var at = view.Placement(entity);
            var screen = camera.WorldToScreenPixel(at);

            // Sprites hang from their pivot; items without one are centred icons.
            var above =
                entity.Appearance.HasSprite && view.Content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
                    ? sprite.PivotY
                    : 12;
            var top = (screen.Y - camera.PixelsFor(above * WorldUnits.PerTile / view.Content.Rules.TileSize)) / ui;
            // The camera stops at the map's edge, so a character in the top row keeps its name on screen.
            if (screen.Y >= 0)
            {
                top = Math.Max(top, lineHeight * 2);
            }

            if (Describe(entity, player, screen.X / ui, top) is { } subject)
            {
                subjects.Add(subject);
            }
        }

        // The overlay works in interface units, so its text is as large as the interface's.
        view.Renderer.Draw(_labels.Build(subjects), new CameraView(0, 0, ui, 1, width, height));
    }

    private LabelSubject? Describe(ReplicaEntity entity, EntityKey player, int x, int top)
    {
        var content = view.Content;
        var dead = entity.Vitals.MaxHp > 0 && entity.Vitals.Hp <= 0;
        double? health = entity.Vitals.MaxHp > 0 ? (double)entity.Vitals.Hp / entity.Vitals.MaxHp : null;
        if (entity.Profile is { } profile)
        {
            var color = entity.Key == player ? new Rgba(160, 255, 160, 255) : new Rgba(255, 255, 255, 255);
            var style = entity.NameStyle;
            if (style.Color != 0)
            {
                color = new Rgba((byte)(style.Color >> 16), (byte)(style.Color >> 8), (byte)style.Color, 255);
            }
            else if (profile.Color != 0)
            {
                color = new Rgba((byte)(profile.Color >> 16), (byte)(profile.Color >> 8), (byte)profile.Color, 255);
            }

            return new LabelSubject(
                entity.Key,
                x,
                top,
                profile.DisplayName,
                color,
                health < 1 && !dead ? health : null,
                style.Title.Length > 0 ? Shortened(view.Localized(new LocalizationKey(style.Title))) : string.Empty
            );
        }

        if (entity.Npc is { } npc && content.Definitions.Npcs.TryGet(npc, out var definition))
        {
            if (dead)
            {
                return null;
            }

            var friendly = definition.Unattackable || definition.Behavior != NpcBehavior.Aggressive;
            return new LabelSubject(
                entity.Key,
                x,
                top,
                view.Localized(definition.Name),
                friendly ? new Rgba(255, 225, 120, 255) : new Rgba(255, 140, 130, 255),
                friendly && health >= 1 ? null : health,
                definition.Title is { } title ? view.Localized(title) : string.Empty,
                view.QuestMark?.Invoke(npc) ?? string.Empty
            );
        }

        return entity.GroundItem is { } ground && content.Definitions.Items.TryGet(ground.Item, out var item)
            ? new LabelSubject(entity.Key, x, top, view.Localized(item.Name), new Rgba(215, 215, 215, 255), null)
            : null;
    }

    // A title longer than the check allows must not cover the screen.
    private static string Shortened(string title) =>
        title.Length <= TitleCommand.MaxLength
            ? title
            : string.Concat(title.AsSpan(0, TitleCommand.MaxLength - 3), "...");

    private bool IsSmallHit(in ClientEvent raised) =>
        raised is DamageRaised damage
        && view.Replica.TryGet(damage.Target, out var target)
        && (long)damage.DamageAmount * 20 < target.Vitals.MaxHp;
}
