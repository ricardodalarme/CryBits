using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Social;
using Gum.Forms.Controls;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Social;

/// <summary>What the profile asks of the selected target, so it names no other feature.</summary>
public interface ITargetedPlayer
{
    /// <summary>The selected player, or <see cref="EntityKey.Empty"/> when the target is not a player.</summary>
    EntityKey Key { get; }
}

/// <summary>
/// What a player leaves open: their picture, class, title, level, worn items and words about themself. The
/// local player's own card also changes what others see.
/// </summary>
public sealed class ProfileWindow(ScreenContext context, ITargetedPlayer target) : ClientWindow(context)
{
    private const int FaceSize = 20;

    private readonly ITargetedPlayer _target = target;
    private InspectionNotice? _seen;
    private EntityKey _asked;
    private TextBox? _about;
    private bool _wasTyping;
    private bool _fillBox;
    private bool _hideLevel;
    private bool _hideEquipment;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Panel;

    // Whether the card shown is the local player's.
    private bool Own => _asked == Context.Player.Key;

    private ProfileCard Card => Context.Self?.Get<ProfileCard>() ?? default;

    /// <summary>Opens the card of the player targeted, or one's own without one.</summary>
    public void Toggle()
    {
        if (IsOpen)
        {
            IsOpen = false;
            return;
        }

        Look(_target.Key is { IsEmpty: false } target ? target : Context.Player.Key);
    }

    /// <summary>Asks the server what a player leaves open; the card opens with the answer.</summary>
    public void Look(EntityKey player)
    {
        _asked = player;
        Context.Requests.Send(() => Context.Session.Commands.InspectAsync(player));
    }

    /// <inheritdoc />
    public override void ReadAlwaysKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.WasPressed(InputAction.Profile))
        {
            Toggle();
        }
    }

    /// <inheritdoc />
    public override void ReadOpenKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (!Own)
        {
            return;
        }

        if (keys.PadPressed(Buttons.X))
        {
            Change(level: !_hideLevel, equipment: _hideEquipment);
        }
        else if (keys.PadPressed(Buttons.Y))
        {
            Change(_hideLevel, !_hideEquipment);
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.profile"] = () => IsOpen;
        bindings.Flags["profile.own"] = () => IsOpen && Own;
        bindings.Flags["target.is_player"] = () => !_target.Key.IsEmpty;
        bindings.Actions["rpg.toggle_profile"] = Toggle;
        bindings.Actions["rpg.close_profile"] = () => IsOpen = false;
        bindings.Actions["rpg.profile_level"] = () => Change(!_hideLevel, _hideEquipment);
        bindings.Actions["rpg.profile_equipment"] = () => Change(_hideLevel, !_hideEquipment);
        bindings.Actions["rpg.profile_save"] = () => Change(_hideLevel, _hideEquipment);
        bindings.Values["hud.profile_button"] = () => Context.Texts.Local("ui.hud.profile_button", "Profile (V)");
        bindings.Values["hud.inspect_button"] = () => Context.Texts.Local("ui.hud.inspect_button", "Look (V)");
        bindings.Values["profile.title"] = () => _seen is { } seen ? seen.Name : string.Empty;
        bindings.Values["profile.detail"] = Detail;
        bindings.Values["profile.about"] = () => _seen is { } seen && !Own ? seen.About : string.Empty;
        bindings.Values["profile.level_button"] = () =>
            _hideLevel
                ? Context.Texts.Local("ui.profile.level_hidden", "Level: only me")
                : Context.Texts.Local("ui.profile.level_shown", "Level: everyone");
        bindings.Values["profile.equipment_button"] = () =>
            _hideEquipment
                ? Context.Texts.Local("ui.profile.equipment_hidden", "Equipment: only me")
                : Context.Texts.Local("ui.profile.equipment_shown", "Equipment: everyone");
        bindings.Values["profile.save_button"] = () => Context.Texts.Local("ui.profile.save", "Save words");
        bindings.Values["profile.about_label"] = () =>
            Own ? Context.Texts.Local("ui.profile.about", "About you (others read this):") : string.Empty;
        bindings.Lists["profile.gear"] = Rows;
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised is ReplicaResetRaised)
        {
            _seen = null;
            IsOpen = false;
            return;
        }

        if (raised is not PlayerInspectedRaised inspected || inspected.Seen is not { } seen)
        {
            return;
        }

        _seen = seen;
        if (Own)
        {
            var card = Card;
            (_hideLevel, _hideEquipment) = (card.HideLevel, card.HideEquipment);
            _fillBox = true;
        }

        IsOpen = true;
        Context.Changed();
    }

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _about =
            screen == "Hud" && ui.ElementOrNull("ProfileAboutBox") is not null ? ui.TextBox("ProfileAboutBox") : null;
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        // A box the player is typing in keeps every key. It gives up the focus on Enter before this runs, and
        // that Enter must not also open the chat.
        if (!IsOpen || !Own || _about is not { } box || !(box.IsFocused || _wasTyping))
        {
            return false;
        }

        if (keys.Pressed(Keys.Enter))
        {
            Change(_hideLevel, _hideEquipment);
        }

        if (keys.Pressed(Keys.Escape) || keys.Pressed(Keys.Enter))
        {
            box.IsFocused = false;
            _wasTyping = false;
            return true;
        }

        return box.IsFocused;
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (_about is not { } box)
        {
            return;
        }

        _wasTyping = box.IsFocused;
        if (!IsOpen)
        {
            box.IsFocused = false;
        }

        if (_fillBox)
        {
            _fillBox = false;
            box.MaxLength = ProfileCard.MaxAbout;
            box.Text = Card.About.ToString() ?? string.Empty;
        }
    }

    // What the box holds is what is saved, so a button never drops words typed and not yet confirmed.
    private void Change(bool level, bool equipment)
    {
        (_hideLevel, _hideEquipment) = (level, equipment);
        var about = _about?.Text ?? Card.About.ToString() ?? string.Empty;
        Context.Requests.Send(() => Context.Session.Commands.SetProfileAsync(about, level, equipment));
        Context.Changed();
    }

    private string Detail()
    {
        if (_seen is not { } seen)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (Context.Content.Definitions.Classes.TryGet(seen.Class, out var found))
        {
            parts.Add(Context.Texts.Text(found.Name));
        }

        parts.Add(
            seen.Level > 0
                ? Context.Texts.Format("ui.hud.target_level", "Level {0}", seen.Level)
                : Context.Texts.Local("ui.profile.level_private", "Level not shown")
        );
        var text = string.Join(", ", parts);
        var title = seen.Title;
        if (!string.IsNullOrEmpty(title))
        {
            text = Context.Texts.Text(new CryBits.Content.Localization.LocalizationKey(title)) + "\n" + text;
        }

        return seen.ShowsEquipment
            ? text
            : text + "\n" + Context.Texts.Local("ui.profile.equipment_private", "Equipment not shown");
    }

    private List<ListEntry> Rows()
    {
        if (_seen is not { } seen)
        {
            return [];
        }

        var rows = new List<ListEntry>();
        var worn = new List<Guid>();
        if (seen.ShowsEquipment)
        {
            var items = seen.Items;
            for (var index = 0; index < Gameplay.Shared.Equipment.EquipmentState.Capacity; index++)
            {
                if (!items[index].IsEmpty && Context.Content.Definitions.Items.TryGet(items[index], out var item))
                {
                    worn.Add(item.Id.Value);
                    rows.Add(
                        new ListEntry(
                            Context.Texts.Format(
                                "ui.equipment.row",
                                "{0}: {1}",
                                ItemText.SlotName(Context, index),
                                Context.Texts.Text(item.Name)
                            ),
                            static () => { }
                        )
                    );
                }
            }
        }

        var look = Context.World.TryGet(_asked, out var entity) ? entity.Appearance.Look : default;
        rows.Insert(
            0,
            new ListEntry(
                seen.Name,
                static () => { },
                Portrait: new Portrait(seen.Class.Value, look.Value, [.. worn], FaceSize)
            )
        );
        return rows;
    }
}
