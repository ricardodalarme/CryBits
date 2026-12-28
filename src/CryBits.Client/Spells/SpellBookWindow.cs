using System.Globalization;
using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Inventory;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Spells;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Spells;

/// <summary>The spells the player knows: choosing one, casting it and putting it on the hotbar.</summary>
public sealed class SpellBookWindow(ScreenContext context) : ClientWindow(context)
{
    private readonly SpellCasting _spells = SpellCasting.Of(context);
    private readonly ItemGrids _grids = ItemGrids.Of(context);
    private int _selected;
    private (Spellbook Book, long Second) _stamp;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Spells;

    /// <summary>The spell the buttons and number keys act on, or empty.</summary>
    public ContentId<SpellDefinition> Selected
    {
        get
        {
            var spells = Known;
            return spells.Count == 0 ? default : spells[Math.Clamp(_selected, 0, spells.Count - 1)].Spell;
        }
    }

    private IReadOnlyList<SpellSlot> Known => Context.Self?.Get<Spellbook>().Known ?? [];

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.spells"] = () => IsOpen;
        bindings.Lists[ItemGridNames.Spells] = Rows;
        bindings.GridDrops[ItemGridNames.Spells] = drop => _grids.Apply(drop);
        bindings.Values["spells.title"] = () => Context.Texts.Local("ui.spells.title", "Spells");
        bindings.Values["spells.detail"] = Detail;
        bindings.Values["spells.hint"] = () =>
            Context.Texts.Local(
                "ui.spells.hint",
                "Click to choose, click again to cast. A number puts it on the hotbar."
            );
        bindings.Values["hud.spells_button"] = () => Context.Texts.Local("ui.hud.spells_button", "Spells (B)");
        bindings.Values["hud.spells_cast"] = () => Context.Texts.Local("ui.spells.cast", "Cast");
        bindings.Values["hud.spells_bind"] = () => Context.Texts.Local("ui.spells.bind", "To hotbar");
        bindings.Actions["rpg.toggle_spells"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_spells"] = () => IsOpen = false;
        bindings.Actions["rpg.cast_selected_spell"] = CastSelected;
        bindings.Actions["rpg.bind_selected_spell"] = BindToFreeSlot;
    }

    /// <inheritdoc />
    public override void Update()
    {
        var player = Context.Self;
        var now = (long)Context.World.LastServerTick;
        var second = 0L;
        var book = player?.Get<Spellbook>() ?? default;
        foreach (var known in book.Slots)
        {
            if (known.ReadyAtTick.Value > now)
            {
                second = now / _spells.TickRate;
                break;
            }
        }

        var stamp = (book, second);
        if (stamp.Equals(_stamp))
        {
            return;
        }

        _stamp = stamp;
        Context.Changed();
    }

    /// <inheritdoc />
    public override void ReadOpenKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Pressed(Keys.Left) || keys.PadPressed(Buttons.DPadLeft))
        {
            MoveSelection(-1);
        }
        else if (keys.Pressed(Keys.Right) || keys.PadPressed(Buttons.DPadRight))
        {
            MoveSelection(1);
        }
        else if (keys.Pressed(Keys.Enter) || keys.PadPressed(Buttons.A))
        {
            CastSelected();
        }
        else if (keys.PadPressed(Buttons.X))
        {
            BindToFreeSlot();
        }
        else if (keys.PressedHotbarSlot() is >= 0 and var slot)
        {
            BindToSlot(slot);
        }
    }

    /// <summary>Moves the choice, as arrow keys and a gamepad do.</summary>
    public void MoveSelection(int delta)
    {
        var count = Known.Count;
        if (count > 0)
        {
            _selected = (Math.Clamp(_selected, 0, count - 1) + delta + count) % count;
            Context.Changed();
        }
    }

    /// <summary>Casts the chosen spell.</summary>
    public void CastSelected()
    {
        if (!Selected.IsEmpty)
        {
            _spells.Cast(Selected);
        }
    }

    /// <summary>Puts the chosen spell on one hotbar position.</summary>
    public void BindToSlot(int slot)
    {
        var spell = Selected;
        if (!spell.IsEmpty)
        {
            Context.Requests.Send(() => Context.Session.Commands.BindSpellAsync(slot, spell));
        }
    }

    /// <summary>Puts the chosen spell on the first empty hotbar position.</summary>
    public void BindToFreeSlot()
    {
        var hotbar = Context.Self?.Hotbar;
        for (var slot = 0; hotbar is not null && slot < Context.Content.Rules.Sizes.HotbarSlots; slot++)
        {
            if (hotbar.Value[slot].IsEmpty)
            {
                BindToSlot(slot);
                return;
            }
        }

        Context
            .State<ChatLog>()
            .Add(Context.Texts.Local("ui.spells.hotbar_full", "The hotbar is full. Press a number to replace one."));
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (
            raised is not SpellRaised
            || raised.Subject != Context.Player.Key
            || !Guid.TryParse(raised.Message, out var value)
            || _spells.Spell(new ContentId<SpellDefinition>(value)) is not { } spell
        )
        {
            return;
        }

        var name = Context.Texts.Text(spell.Name);
        switch ((SpellEventKind)raised.Detail)
        {
            case SpellEventKind.Learned:
                var learned = Context.Texts.Format("ui.spells.learned", "You learned {0}.", name);
                Context.State<ChatLog>().Add(learned);
                Context.State<ChatLog>().Announce(learned);
                break;
            case SpellEventKind.Interrupted:
                Context
                    .State<ChatLog>()
                    .Add(Context.Texts.Format("ui.spells.interrupted", "{0} was interrupted.", name));
                break;
        }
    }

    private List<ListEntry> Rows()
    {
        var listed = _spells.Listed();
        var rows = new List<ListEntry>(listed.Count);
        foreach (var (at, id, spell) in listed)
        {
            var seconds = _spells.CooldownSeconds(id);
            var chosen = id == Selected;
            rows.Add(
                new ListEntry(
                    Context.Texts.Text(spell.Name),
                    () =>
                    {
                        if (Selected == id)
                        {
                            _spells.Cast(id);
                        }
                        else
                        {
                            _selected = at;
                            Context.Changed();
                        }
                    },
                    new ItemSlot(
                        spell.Icon.IsEmpty ? null : spell.Icon,
                        seconds > 0 ? string.Create(CultureInfo.InvariantCulture, $"{seconds}s")
                            : chosen ? ">"
                            : string.Empty,
                        Context.Texts.Text(spell.Name) + "\n" + _spells.Describe(id, spell),
                        Accent: chosen ? new LookTint(255, 215, 90, 255) : null
                    )
                )
            );
        }

        return rows;
    }

    private string Detail()
    {
        var id = Selected;
        return _spells.Spell(id) is { } spell
            ? Context.Texts.Text(spell.Name) + "\n" + _spells.Describe(id, spell)
            : Context.Texts.Local("ui.spells.none", "You know no spells yet.");
    }
}
