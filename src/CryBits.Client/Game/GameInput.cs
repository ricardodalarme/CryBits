using CryBits.Client.Commands;
using CryBits.Content.Definitions;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Modules;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Contracts.Events;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Game;

// What the keys do that is not a window's: walking, fighting, picking up and talking.
internal sealed class GameInput(ClientGraph graph, ScreenList screens, ScreenKeys keys)
{
    private const int ReachUnits = 2 * 1024;
    private const int BodyUnits = 640;
    private const double TicksPerSecond = 30;

    private readonly ClientGraph _graph = graph;
    private readonly ScreenList _screens = screens;
    private readonly ScreenKeys _keys = keys;
    private readonly InputTickClock _inputTick = new(ticksPerSecond: 30);
    private bool _moving;
    private bool _picked;
    private double _attackWait;
    private Action<string, bool> _play = static (_, _) => { };
    private Action<AssetId> _playAsset = static _ => { };
    private Action<ContentId<VisualEffectDefinition>> _showSwing = static _ => { };

    /// <summary>Whether this frame asked to switch full screen, with F11 or Alt+Enter.</summary>
    public bool WantsFullScreen =>
        _keys.Pressed(Keys.F11)
        || ((_keys.Keyboard.IsKeyDown(Keys.LeftAlt) || _keys.Keyboard.IsKeyDown(Keys.RightAlt))
            && _keys.Pressed(Keys.Enter));

    public void Reset() => _inputTick.Reset();

    /// <summary>
    /// Targets the character a click on the world landed on. Picking a friend swings at nobody, so the
    /// choice stays.
    /// </summary>
    public void Click(EntityKey clicked)
    {
        var target = _screens.Get<PlayerTarget>();
        _picked = target.Select(clicked) && target.Friendly;
    }

    /// <summary>Enter sends the form of a menu screen while one of its boxes is being typed in.</summary>
    public void ReadMenuKeys()
    {
        if (_keys.Pressed(Keys.Enter) && GumInterface.HasKeyboardFocus)
        {
            _screens.Get<MenusWindow>().Submit();
        }
    }

    /// <summary>The keys that answer at once, with a sound where there is one. A focused text box keeps them.</summary>
    public void ReadSoundKeys(
        Action<string, bool> play, Action<AssetId> playAsset, Action<ContentId<VisualEffectDefinition>> showSwing)
    {
        (_play, _playAsset, _showSwing) = (play, playAsset, showSwing);
        if (GumInterface.HasKeyboardFocus)
        {
            return;
        }

        _screens.ReadAlwaysKeys(_keys);
        if (_keys.WasPressed(InputAction.Attack))
        {
            Swing();
        }

        if (_keys.WasPressed(InputAction.Pickup))
        {
            play("pickup", false);
        }
    }

    public void ReadPlayKeys(double seconds)
    {
        KeyReach reach = _screens.ReadKeys(_keys);
        if (reach == KeyReach.Captured)
        {
            Stand();
            _inputTick.Reset();
            return;
        }

        bool modal = reach == KeyReach.Modal;
        _attackWait -= seconds;
        if (!modal)
        {
            Act();
        }

        // One movement input per server tick, including standing, so prediction and the server process
        // the same stream of sequences.
        if (!_inputTick.Advance(seconds))
        {
            return;
        }

        (Heading heading, bool run) = HeldHeading(modal);

        // The server refuses a dead character's moves; predicting them would walk the body and snap it back.
        if (_screens.Player is { Vitals: { MaxHp: > 0, Hp: <= 0 } })
        {
            heading = Heading.None;
        }

        _moving = heading != Heading.None;
        _ = _graph.Session.Commands.SendMoveAsync(heading, run);
    }

    public void Stand()
    {
        if (_moving)
        {
            _moving = false;
            _ = _graph.Session.Commands.SendMoveAsync(Heading.None, run: false);
        }
    }

    private void Act()
    {
        PlayerTarget target = _screens.Get<PlayerTarget>();
        if (_keys.WasPressed(InputAction.TargetNext))
        {
            target.Cycle();
        }

        if (_keys.WasPressed(InputAction.TargetAlly))
        {
            target.CycleAlly();
        }

        if (_keys.WasPressed(InputAction.TargetClear))
        {
            target.Clear();
        }

        // A held key keeps attacking at the weapon's pace.
        _picked &= _keys.Input.IsDown(InputAction.Attack);
        var pressed = !_picked && _keys.WasPressed(InputAction.Attack);
        var repeats = !_picked && !pressed && _attackWait <= 0 && _keys.Input.IsDown(InputAction.Attack);
        if (pressed || repeats)
        {
            var weapon = Weapon();
            var reach = weapon is null ? ReachUnits : (weapon.RangeTiles * WorldUnits.PerTile) + BodyUnits;
            // A shot needs nobody in reach: it flies the way the character faces.
            var shoots = weapon is { Shape: WeaponShape.Projectile };
            var foe = target.ResolveAttack(reach, monstersOnly: shoots);
            if (foe is not null || shoots)
            {
                var ticks = weapon is { AttackTicks: > 0 }
                    ? weapon.AttackTicks
                    : _screens.Context.Content.Rules.Combat.AttackCooldownTicks;

                // One tick to spare, so a repeat does not reach the server early.
                _attackWait = (ticks + 1) / TicksPerSecond;
                if (foe is not null)
                {
                    target.Select(foe.Key);
                }

                var aimed = foe?.Key ?? EntityKey.Empty;
                _screens.Context.Requests.Send(() => _graph.Session.Commands.AttackAsync(aimed));
                if (repeats)
                {
                    Swing();
                }
            }
        }

        if (_keys.WasPressed(InputAction.Pickup) && Nearest(EntityKind.GroundItem) is { } loot)
        {
            _screens.Context.Requests.Send(() => _graph.Session.Commands.PickUpAsync(loot.Key));
        }

        bool interactConsumed = RunModuleBindings();
        if (_keys.WasPressed(InputAction.Interact) && !interactConsumed)
        {
            Talk();
        }
    }

    /// <summary>How the worn weapon attacks, or <see langword="null"/> for bare hands and plain weapons.</summary>
    private WeaponProfile? Weapon()
    {
        if (_screens.Player?.Equipment is not { } equipment || equipment.Slots.Length <= (int)EquipmentSlot.Weapon)
        {
            return null;
        }

        var slot = equipment[(int)EquipmentSlot.Weapon];
        return !slot.IsEmpty && _screens.Context.Content.Definitions.Items.TryGet(slot.Item, out var item)
            ? item.Weapon
            : null;
    }

    private void Swing()
    {
        if (Weapon() is { SwingVisual: { } visual })
        {
            _showSwing(visual);
        }

        if (Weapon() is { SwingSound.IsEmpty: false } weapon)
        {
            _playAsset(weapon.SwingSound);
        }
        else
        {
            _play("swing", true);
        }
    }

    private (Heading Heading, bool Run) HeldHeading(
        bool modal)
    {
        KeyboardState keyboard = _keys.Keyboard;
        if (modal)
        {
            // While a window is open the arrows and pad navigate it; only WASD/Shift still walk.
            int rawX = (keyboard.IsKeyDown(Keys.D) ? 1 : 0) - (keyboard.IsKeyDown(Keys.A) ? 1 : 0);
            int rawY = (keyboard.IsKeyDown(Keys.S) ? 1 : 0) - (keyboard.IsKeyDown(Keys.W) ? 1 : 0);
            bool rawRun = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
            return (MovementInput.ToHeading(rawX, rawY, 0f, 0f), rawRun);
        }

        int x = DigitalAxis(InputAction.MoveRight) - DigitalAxis(InputAction.MoveLeft);
        int y = DigitalAxis(InputAction.MoveDown) - DigitalAxis(InputAction.MoveUp);
        bool run = _keys.Input.IsDown(InputAction.Run);
        InputSample sample = _keys.Input.Current;
        return (MovementInput.ToHeading(x, y, sample.LeftStickX, sample.LeftStickY), run);
    }

    /// <summary>Whether a key, D-pad, or mouse binding of one movement action is active.</summary>
    /// <param name="action">The movement action.</param>
    /// <returns>One when a digital binding is held, otherwise zero.</returns>
    /// <remarks>
    /// The stick directions are left to <see cref="MovementInput"/>, which turns the analog axes into a
    /// heading with every angle instead of collapsing them to the four cardinal actions.
    /// </remarks>
    private int DigitalAxis(InputAction action)
    {
        InputActionMap map = _keys.Input.Map;
        InputSample sample = _keys.Input.Current;
        foreach (InputBinding binding in map[action])
        {
            InputControl control = binding.Control;
            if (control is InputControl.GamepadLeftStickUp
                or InputControl.GamepadLeftStickDown
                or InputControl.GamepadLeftStickLeft
                or InputControl.GamepadLeftStickRight)
            {
                continue;
            }

            if (sample.IsActive(control, map.Deadzone))
            {
                return 1;
            }
        }

        return 0;
    }

    private void Talk()
    {
        if (_screens.Player is not { } self)
        {
            return;
        }

        // The predicted turn: the server has it before it reads the talk key.
        var (from, facing) = _graph.Runtime.Prediction is { } predicted
            ? (predicted.Position.World, predicted.Position.Facing)
            : (self.Position.World, self.Position.Facing);
        var npc = Nearest(entity => TalkFacing.Faces(from, facing, entity.Position.World), EntityKind.Npc);
        if (NearestEvent(from, facing) is { } use && (npc is null || use.Distance <= DistanceSquared(npc)))
        {
            _screens.Context.Requests.Send(() => _graph.Session.Commands.UseEventAsync(use.Placement));
        }
        else if (npc is not null)
        {
            _screens.Context.Requests.Send(() => _graph.Session.Commands.InteractAsync(npc.Key));
        }
    }

    private bool RunModuleBindings()
    {
        var bindings = _graph.Modules.Client.Bindings;
        if (bindings.Length == 0)
        {
            return false;
        }

        ReplicaEntity? target = Nearest(EntityKind.Npc, EntityKind.GroundItem, EntityKind.Effect);
        var context = new InputContext(
            target is { } found ? new EntityHandle(found.WireId.Value, 1) : EntityHandle.None,
            target?.Kind,
            target?.Npc);
        var consumedInteract = false;

        foreach (var binding in bindings)
        {
            if (TryKey(binding.Key, out Keys key)
                && _keys.Pressed(key)
                && binding.TryRun(in context, _graph.Session.Commands))
            {
                consumedInteract |= key == Keys.E;
            }
        }

        return consumedInteract;
    }

    private static bool TryKey(InputControl control, out Keys key)
    {
        if (control is >= InputControl.A and <= InputControl.Z)
        {
            key = (Keys)((int)'A' + ((int)control - (int)InputControl.A));
            return true;
        }

        if (control is >= InputControl.Digit0 and <= InputControl.Digit9)
        {
            key = (Keys)((int)'0' + ((int)control - (int)InputControl.Digit0));
            return true;
        }

        key = control switch
        {
            InputControl.Space => Keys.Space,
            InputControl.Enter => Keys.Enter,
            InputControl.Escape => Keys.Escape,
            InputControl.Tab => Keys.Tab,
            InputControl.Shift => Keys.LeftShift,
            InputControl.Control => Keys.LeftControl,
            InputControl.Alt => Keys.LeftAlt,
            InputControl.ArrowUp => Keys.Up,
            InputControl.ArrowDown => Keys.Down,
            InputControl.ArrowLeft => Keys.Left,
            InputControl.ArrowRight => Keys.Right,
            _ => Keys.None,
        };
        return key != Keys.None;
    }

    private long DistanceSquared(ReplicaEntity entity)
    {
        var self = _screens.Player!.Position.World;
        long x = entity.Position.World.X - self.X;
        long y = entity.Position.World.Y - self.Y;
        return (x * x) + (y * y);
    }

    // The event in reach that answers the talk key, and how far the nearest tile of it is.
    private (int Placement, long Distance)? NearestEvent(WorldPosition from, Direction facing)
    {
        if (_screens.Player is not { } self
            || !_screens.Context.Content.Maps.TryGet(self.Events.Map, out var map))
        {
            return null;
        }

        // The server's reach for events: a tile and a half.
        long reach = WorldUnits.PerTile + (WorldUnits.PerTile / 2);
        (int Placement, long Distance)? best = null;
        var at = self.Position.World;
        foreach (var seen in self.Events.Seen)
        {
            if (seen.Placement >= map.Definition.Events.Length)
            {
                continue;
            }

            var placement = map.Definition.Events[seen.Placement];
            if (!_screens.Context.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                || seen.Page >= definition.Pages.Length
                || definition.Pages[seen.Page] is not { Trigger: EventTrigger.Talk, Commands.IsEmpty: false })
            {
                continue;
            }

            long left = (long)placement.Position.X * WorldUnits.PerTile;
            long top = (long)placement.Position.Y * WorldUnits.PerTile;
            long x = Math.Max(0, Math.Max(left - at.X, at.X - (left + ((long)placement.Width * WorldUnits.PerTile) - 1)));
            long y = Math.Max(0, Math.Max(top - at.Y, at.Y - (top + ((long)placement.Height * WorldUnits.PerTile) - 1)));
            var distance = (x * x) + (y * y);
            var area = new WorldRect(
                (int)left, (int)top, placement.Width * WorldUnits.PerTile, placement.Height * WorldUnits.PerTile);
            if (!TalkFacing.Faces(from, facing, area))
            {
                continue;
            }

            if (distance <= reach * reach && (best is null || distance < best.Value.Distance))
            {
                best = (seen.Placement, distance);
            }
        }

        return best;
    }

    private ReplicaEntity? Nearest(params EntityKind[] kinds) => Nearest(static _ => true, kinds);

    private ReplicaEntity? Nearest(Func<ReplicaEntity, bool> wanted, params EntityKind[] kinds)
    {
        if (_screens.Player is not { } self)
        {
            return null;
        }

        ReplicaEntity? best = null;
        long bestDistance = (long)ReachUnits * ReachUnits;
        foreach (ReplicaEntity entity in _graph.World.Entities)
        {
            var corpse = entity.Kind == EntityKind.Npc && entity.Vitals is { MaxHp: > 0, Hp: <= 0 };
            if (corpse || entity.Key == self.Key || !kinds.Contains(entity.Kind) || !wanted(entity))
            {
                continue;
            }

            long x = entity.Position.World.X - self.Position.World.X;
            long y = entity.Position.World.Y - self.Position.World.Y;
            if ((x * x) + (y * y) <= bestDistance)
            {
                best = entity;
                bestDistance = (x * x) + (y * y);
            }
        }

        return best;
    }
}
