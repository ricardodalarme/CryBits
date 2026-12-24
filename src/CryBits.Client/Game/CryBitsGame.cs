using CryBits.Client.Screens.Settings;
using CryBits.Client.Screens.CombatLog;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Startup;
using CryBits.Contracts.Events;
using System.Globalization;
using CryBits.Client.Commands;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Modules;
using CryBits.Client.MonoGame;
using CryBits.Client.Script;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.World;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Contracts.Movement.Free;
using Gum;
using Gum.Forms.Controls;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Game;

/// <summary>The window: it pumps the session, reads the keyboard and draws the world and interface.</summary>
internal sealed partial class CryBitsGame : Microsoft.Xna.Framework.Game
{
    private const int ReachUnits = 2 * 1024;

    private readonly ClientGraph _graph;
    private readonly LaunchOptions _options;
    private readonly GraphicsDeviceManager _graphics;
    private readonly InputTickClock _inputTick = new(ticksPerSecond: 30);
    private InputState _inputState = null!;
    private ClientScreens _screens = null!;
    private GumInterface _interface = null!;
    private WorldView _world = null!;
    private KeyboardState _previous;
    private GamePadState _previousPad;
    private double _elapsed;
    private bool _entered;
    private bool _captured;
    private bool _moving;

    public CryBitsGame(ClientGraph graph, LaunchOptions options)
    {
        _graph = graph;
        _options = options;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = options.Size.Width,
            PreferredBackBufferHeight = options.Size.Height,
        };
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        // Full screen covers the desktop without changing the monitor's mode.
        _graphics.HardwareModeSwitch = false;
        Window.Title = "CryBits";
        _script = options.Script is { } file
            ? ScriptPlayer.Parse(File.ReadAllText(file), Environment.ProcessId.ToString(CultureInfo.InvariantCulture))
            : options.Agent ? ScriptPlayer.Interactive() : null;
    }

    protected override void Initialize()
    {
        string optionsPath = Path.Combine(_graph.Game.Root, "user-options.txt");
        bool hasOptions = File.Exists(optionsPath);
        var optionsStore = new ClientOptionsStore(optionsPath);
        _screens = new ClientScreens(
            _graph.Session,
            _graph.Runtime,
            _graph.World,
            _graph.Player,
            () => _graph.Game.Snapshot,
            optionsStore);
        _inputState = new InputState(_screens.Preferences.Current.Bindings);
        if (!hasOptions && _options.Volume != ClientOptions.DefaultMasterVolume)
        {
            _screens.Get<SettingsWindow>().SetMasterVolume(_options.Volume);
        }

        // The compiled bundle carries the game's interface; a game without one uses the client's default.
        Interface.InterfaceFiles interfaceFiles = _graph.Game.UiFiles.IsDefaultOrEmpty
            ? Interface.InterfaceFiles.FromFolder(Path.Combine(AppContext.BaseDirectory, "ui"))
            : Interface.InterfaceFiles.FromBundle(_graph.Game.UiFiles, _graph.Game.Snapshot.Revision);
        interfaceFiles.Mount();
        _interface = new GumInterface(
            this,
            interfaceFiles,
            _screens.Bindings,
            Icon,
            _script,
            () => (GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height),
            _screens.Preferences.WindowPositionFor,
            _screens.Preferences.RememberWindowPosition);
        _world = new WorldView(
            GraphicsDevice,
            _graph.Game,
            _graph.Game.Snapshot,
            _graph.World,
            _graph.Runtime.Events,
            interfaceFiles,
            () => _graph.Runtime.Prediction);
        StartSound();
        _screens.Preferences.Changed += ApplyOptions;
        ApplyOptions(_screens.Preferences.Current);
        _interface.Clicked = () => _sound.Play("click");
        Show(_screens.Screen);
        if (_options.User is { } user && _options.Password is { } password)
        {
            _screens.LogIn(user, password);
        }

        StartAgent();
        base.Initialize();
    }

    private void ApplyOptions(ClientOptions options)
    {
        _sound.ApplyVolumes(options.MasterVolume, options.MusicVolume, options.SoundVolume, options.AmbientVolume, options.Mute);
        _inputState.SetMap(options.Bindings);
        _world.ReduceFlashing = options.ReduceFlashing;
        _world.LessWeather = options.LessWeather;
        _world.HideSmallNumbers = options.HideSmallNumbers;
        _world.Words = _screens.Local;
    }

    protected override void Update(GameTime gameTime)
    {
        _elapsed += gameTime.ElapsedGameTime.TotalSeconds;
        _graph.Session.Pump();
        _screens.Update();
        if (_interface.ScreenName != _screens.Screen)
        {
            Show(_screens.Screen);
        }

        if (!_entered && _screens.Screen == "Characters" && _options.Character is { } character)
        {
            _entered = true;
            _screens.Play(character);
        }

        FitInterface();
        ServeAgent(gameTime.ElapsedGameTime.TotalSeconds);
        PlayScript(gameTime.ElapsedGameTime.TotalSeconds);
        GumService.Default.Update(gameTime);
        _interface.Update();

        KeyboardState keyboard = _script?.Keyboard ?? Keyboard.GetState();
        GamePadState pad = GamePad.GetState(PlayerIndex.One);
        _inputState.Sample(MonoGameInput.Sample(keyboard, pad));
        if (ReadFullScreenKeys(keyboard))
        {
            _previous = keyboard;
            base.Update(gameTime);
            return;
        }

        if (_screens.Screen == "Hud" && (IsActive || _script is not null))
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
            _screens.WatchDanger(CurrentMap());
            ReadKeys(keyboard, pad, gameTime.ElapsedGameTime.TotalSeconds);
        }
        else if (_screens.Screen == "Hud")
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
        }
        else if (keyboard.IsKeyDown(Keys.Enter) && _previous.IsKeyUp(Keys.Enter) && GumInterface.HasKeyboardFocus)
        {
            _screens.Submit();
        }

        if (_screens.Screen == "Hud" && CurrentMap() is { } sky)
        {
            _world.ClockOffset = _graph.Session.ClockOffset;
            _world.TickRate = _graph.Session.TickRate;
            _world.UpdateSky(gameTime.ElapsedGameTime.TotalSeconds, sky, _graph.Runtime.ServerTick);
            _screens.TellTime(_world.MinuteOfDay);
        }

        float elapsed = (float)gameTime.ElapsedGameTime.TotalSeconds;
        MapContent? activeMap = _screens.Screen == "Hud" ? CurrentMap() : null;
        Hear(elapsed, activeMap);
        _sound.Music(
            activeMap?.Definition.Environment.Music,
            elapsed);
        _previous = keyboard;
        _previousPad = pad;
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (Minimised)
        {
            base.Draw(gameTime);
            return;
        }

        GraphicsDevice.Clear(new Color(14, 16, 22));
        if (_screens.Screen == "Hud" && CurrentMap() is { } map)
        {
            _world.Draw(
                map,
                _graph.Player.Key,
                GraphicsDevice.Viewport.Width,
                GraphicsDevice.Viewport.Height);
        }

        GumService.Default.Draw();
        CaptureForScript();
        if (!_captured && _options.Screenshot is { } path && _elapsed >= _options.ScreenshotAfter)
        {
            _captured = true;
            Capture(path);
            Exit();
        }

        base.Draw(gameTime);
    }

    private void Show(string screen)
    {
        _interface.Show(screen);
        if (screen is "Login" or "Register")
        {
            _screens.Credentials = () =>
                (_interface.TextBox("Username").Text ?? string.Empty, _interface.PasswordBox("Password").Password ?? string.Empty);
            if (screen == "Register")
            {
                _screens.ConfirmPassword = () => _interface.PasswordBox("Confirm").Password ?? string.Empty;
                _screens.RegistrationEmail = () => _interface.TextBox("Email").Text ?? string.Empty;
            }

            _interface.TextBox("Username").IsFocused = true;
        }
        else if (screen == "Recover")
        {
            _screens.RecoveryInputs = () => (
                _interface.TextBox("RecoverUsername").Text ?? string.Empty,
                _interface.TextBox("RecoveryCode").Text ?? string.Empty,
                _interface.PasswordBox("RecoverPassword").Password ?? string.Empty,
                _interface.PasswordBox("RecoverConfirm").Password ?? string.Empty);
            _interface.TextBox("RecoverUsername").IsFocused = true;
        }
        else if (screen == "Account")
        {
            _screens.ChangePasswordInputs = () => (
                _interface.PasswordBox("CurrentPassword").Password ?? string.Empty,
                _interface.PasswordBox("NewPassword").Password ?? string.Empty,
                _interface.PasswordBox("NewConfirm").Password ?? string.Empty);
            _screens.DeleteAccountPassword = () =>
                _interface.PasswordBox("DeletePassword").Password ?? string.Empty;
            _interface.PasswordBox("CurrentPassword").IsFocused = true;
        }
        else if (screen == "Characters")
        {
            _screens.NewCharacterName = () => _interface.TextBox("CharacterName").Text ?? string.Empty;
        }
        else
        {
            _inputTick.Reset();
            foreach (var window in _options.Open?.Split(',') ?? [])
            {
                if (_screens.Bindings.Actions.TryGetValue("rpg.toggle_" + window, out var toggle))
                {
                    toggle();
                }
            }
        }
    }

    private MapContent? CurrentMap()
    {
        var content = _graph.Game.Snapshot;
        foreach (MapContent map in content.Maps.All)
        {
            if (map.Definition.Id == _graph.World.CurrentMap)
            {
                return map;
            }
        }

        return null;
    }

    private void ReadKeys(KeyboardState keyboard, GamePadState pad, double seconds)
    {
        bool Pressed(Keys key) => keyboard.IsKeyDown(key) && _previous.IsKeyUp(key);
        bool PadPressed(Buttons button) => pad.IsButtonDown(button) && _previousPad.IsButtonUp(button);

        TextBox chat = _interface.TextBox("ChatBox");
        if (_screens.DialogueOpen)
        {
            Stand();
            ReadDialogueKeys(Pressed, PadPressed);
            _inputTick.Reset();
            return;
        }

        if (chat.IsFocused)
        {
            Stand();

            if (Pressed(Keys.Enter) || Pressed(Keys.Escape))
            {
                if (Pressed(Keys.Enter) && !string.IsNullOrWhiteSpace(chat.Text))
                {
                    _screens.Say(chat.Text);
                }

                chat.Text = string.Empty;
                chat.IsFocused = false;
            }

            return;
        }

        if (_screens.BindingCaptureAction is not null)
        {
            Stand();
            if (TryCaptureBinding(keyboard, pad, Pressed))
            {
                _inputTick.Reset();
            }

            return;
        }

        if (_inputState.WasPressed(InputAction.Chat) || Pressed(Keys.Enter))
        {
            chat.IsFocused = true;
            Stand();
            _inputTick.Reset();
            return;
        }

        if (_inputState.WasPressed(InputAction.Inventory))
        {
            _screens.InventoryOpen = !_screens.InventoryOpen;
        }

        if (_inputState.WasPressed(InputAction.Character))
        {
            _screens.CharacterOpen = !_screens.CharacterOpen;
        }

        if (_inputState.WasPressed(InputAction.Equipment))
        {
            _screens.EquipmentOpen = !_screens.EquipmentOpen;
        }

        if (_inputState.WasPressed(InputAction.Quests))
        {
            _screens.QuestLogOpen = !_screens.QuestLogOpen;
        }

        if (_inputState.WasPressed(InputAction.CombatLog))
        {
            _screens.Get<CombatLogWindow>().IsOpen = !_screens.Get<CombatLogWindow>().IsOpen;
        }

        if (_inputState.WasPressed(InputAction.Party))
        {
            _screens.PartyOpen = !_screens.PartyOpen;
        }

        if (_inputState.WasPressed(InputAction.Trade))
        {
            _screens.TradeOpen = !_screens.TradeOpen;
        }

        if (_inputState.WasPressed(InputAction.Settings))
        {
            _screens.Get<SettingsWindow>().IsOpen = !_screens.Get<SettingsWindow>().IsOpen;
        }

        if (_inputState.WasPressed(InputAction.KeyBindings))
        {
            _screens.KeyBindingsOpen = !_screens.KeyBindingsOpen;
        }

        bool itemWindows = _screens.InventoryOpen || _screens.EquipmentOpen || _screens.Shop is not null;
        bool overlayWindows = _screens.QuestLogOpen
            || _screens.Get<CombatLogWindow>().IsOpen
            || _screens.PartyOpen
            || _screens.TradeOpen
            || _screens.Get<SettingsWindow>().IsOpen
            || _screens.KeyBindingsOpen;
        bool modal = itemWindows || overlayWindows;
        if (itemWindows)
        {
            ReadItemKeys(keyboard, pad, Pressed, PadPressed);
            if (_inputState.WasPressed(InputAction.DropItem)
                && _interface.ActiveGridName == ClientScreens.InventoryGrid
                && _interface.SelectedCell >= 0)
            {
                _screens.DropItem(_interface.SelectedCell);
            }
        }
        else if (_screens.TradeOpen)
        {
            if (Pressed(Keys.Up) || PadPressed(Buttons.DPadUp))
            {
                _screens.MoveTradePlayerSelection(-1);
            }
            else if (Pressed(Keys.Down) || PadPressed(Buttons.DPadDown))
            {
                _screens.MoveTradePlayerSelection(1);
            }
            else if ((Pressed(Keys.Enter) || Pressed(Keys.Space) || PadPressed(Buttons.A))
                && _screens.TradePartner.IsEmpty
                && !_screens.SelectedTradePlayer.IsEmpty)
            {
                _screens.InviteToTrade(_screens.SelectedTradePlayer);
            }
        }

        if (_inputState.WasPressed(InputAction.Menu) && !_interface.CancelGrid())
        {
            CloseOverlayAndItemWindows();
        }

        if (modal && PadPressed(Buttons.B) && !_interface.CancelGrid())
        {
            CloseOverlayAndItemWindows();
        }

        if (!modal && _inputState.WasPressed(InputAction.TargetNext))
        {
            _screens.Get<PlayerTarget>().Cycle();
        }

        if (!modal && _inputState.WasPressed(InputAction.Attack) && _screens.Get<PlayerTarget>().ResolveAttack(ReachUnits) is { } foe)
        {
            _screens.Get<PlayerTarget>().Select(foe.Key);
            _screens.Send(() => _graph.Session.AttackAsync(foe.Key));
        }

        if (!modal && _inputState.WasPressed(InputAction.Pickup) && Nearest(EntityKind.GroundItem) is { } loot)
        {
            _screens.Send(() => _graph.Session.PickUpAsync(loot.Key));
        }

        if (!modal)
        {
            int hotbarKey = PressedHotbarSlot();
            if (hotbarKey >= 0)
            {
                _screens.UseHotbar(hotbarKey);
            }

            if (PadPressed(Buttons.LeftShoulder))
            {
                _screens.NextHotbar();
            }

            if (_previousPad.Triggers.Left <= 0.5f && pad.Triggers.Left > 0.5f)
            {
                _screens.UseHotbar(_screens.SelectedHotbar);
            }

            bool interactConsumed = RunModuleBindings(keyboard);
            if (_inputState.WasPressed(InputAction.Interact) && !interactConsumed)
            {
                Talk();
            }
        }

        // One movement input per server tick, including standing, so prediction and the server process
        // the same stream of sequences.
        if (!_inputTick.Advance(seconds))
        {
            return;
        }

        (Heading heading, bool run) = HeldHeading(keyboard, pad, modal);

        // The server refuses a dead character's moves; predicting them would walk the body and snap it back.
        if (_screens.Player is { Vitals: { MaxHp: > 0, Hp: <= 0 } })
        {
            heading = Heading.None;
        }

        _moving = heading != Heading.None;
        _ = _graph.Session.SendMoveAsync(heading, run);
    }

    private bool TryCaptureBinding(KeyboardState keyboard, GamePadState pad, Func<Keys, bool> pressed)
    {
        foreach (Keys key in keyboard.GetPressedKeys())
        {
            if (!pressed(key))
            {
                continue;
            }

            if (key == Keys.Escape)
            {
                _screens.CancelBindingsCapture();
                return true;
            }

            InputControl control = MonoGameInput.FromKey(key);
            if (control != InputControl.None)
            {
                _screens.CaptureBinding(control);
                return true;
            }
        }

        if (pad.IsConnected)
        {
            ReadOnlySpan<Buttons> buttons =
            [
                Buttons.A,
                Buttons.B,
                Buttons.X,
                Buttons.Y,
                Buttons.Back,
                Buttons.Start,
                Buttons.DPadUp,
                Buttons.DPadDown,
                Buttons.DPadLeft,
                Buttons.DPadRight,
                Buttons.LeftShoulder,
                Buttons.RightShoulder,
                Buttons.LeftStick,
                Buttons.RightStick,
                Buttons.BigButton,
            ];
            foreach (Buttons button in buttons)
            {
                if (pad.IsButtonDown(button) && _previousPad.IsButtonUp(button))
                {
                    InputControl control = MonoGameInput.FromButton(button);
                    if (control != InputControl.None)
                    {
                        _screens.CaptureBinding(control);
                        return true;
                    }
                }
            }

            if (_previousPad.Triggers.Left <= 0.5f && pad.Triggers.Left > 0.5f)
            {
                _screens.CaptureBinding(InputControl.GamepadTriggerLeft);
                return true;
            }

            if (_previousPad.Triggers.Right <= 0.5f && pad.Triggers.Right > 0.5f)
            {
                _screens.CaptureBinding(InputControl.GamepadTriggerRight);
                return true;
            }
        }

        return false;
    }

    private static readonly Keys[] DialogueNumberKeys =
    [
        Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.D5, Keys.D6, Keys.D7, Keys.D8,
    ];

    private static readonly Keys[] DialoguePadNumberKeys =
    [
        Keys.NumPad1, Keys.NumPad2, Keys.NumPad3, Keys.NumPad4,
        Keys.NumPad5, Keys.NumPad6, Keys.NumPad7, Keys.NumPad8,
    ];

    private void ReadDialogueKeys(
        Func<Keys, bool> pressed,
        Func<Buttons, bool> padPressed)
    {
        if (pressed(Keys.Up) || pressed(Keys.W) || padPressed(Buttons.DPadUp))
        {
            _screens.MoveDialogueSelection(-1);
        }

        if (pressed(Keys.Down) || pressed(Keys.S) || padPressed(Buttons.DPadDown))
        {
            _screens.MoveDialogueSelection(1);
        }

        for (var index = 0; index < DialogueNumberKeys.Length; index++)
        {
            if (pressed(DialogueNumberKeys[index]) || pressed(DialoguePadNumberKeys[index]))
            {
                _screens.ChooseDialogueOrdinal(index);
                return;
            }
        }

        if (pressed(Keys.Enter) || pressed(Keys.Space) || pressed(Keys.E) || padPressed(Buttons.A))
        {
            _screens.ConfirmDialogue();
        }
        else if (pressed(Keys.Escape) || padPressed(Buttons.B) || padPressed(Buttons.Back))
        {
            _screens.CancelDialogue();
        }
    }

    private void ReadItemKeys(
        KeyboardState keyboard,
        GamePadState pad,
        Func<Keys, bool> pressed,
        Func<Buttons, bool> padPressed)
    {
        if (pressed(Keys.Tab) || padPressed(Buttons.RightShoulder))
        {
            _interface.NextGrid();
        }

        if (pressed(Keys.Up) || padPressed(Buttons.DPadUp))
        {
            _interface.NavigateGrid(ItemGridDirection.Up);
        }

        if (pressed(Keys.Down) || padPressed(Buttons.DPadDown))
        {
            _interface.NavigateGrid(ItemGridDirection.Down);
        }

        if (pressed(Keys.Left) || padPressed(Buttons.DPadLeft))
        {
            _interface.NavigateGrid(ItemGridDirection.Left);
        }

        if (pressed(Keys.Right) || padPressed(Buttons.DPadRight))
        {
            _interface.NavigateGrid(ItemGridDirection.Right);
        }

        if (pressed(Keys.X) || padPressed(Buttons.X))
        {
            _interface.BeginGridMove();
        }

        if (pressed(Keys.E))
        {
            _interface.EquipGrid();
        }

        if (padPressed(Buttons.Y))
        {
            _interface.EquipOrSplitGrid();
        }

        if (pressed(Keys.Enter) || pressed(Keys.Space) || padPressed(Buttons.A))
        {
            bool split = !padPressed(Buttons.A)
                && (keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift));
            _interface.ActivateGrid(split);
        }

        if (padPressed(Buttons.Back))
        {
            _interface.CancelGrid();
        }

        int hotbarSlot = PressedHotbarSlot();
        if (hotbarSlot >= 0
            && _interface.ActiveGridName == ClientScreens.InventoryGrid
            && _interface.SelectedCell >= 0)
        {
            _screens.ApplyGridDrop(new ItemGridDrop(
                ClientScreens.InventoryGrid,
                _interface.SelectedCell,
                ClientScreens.HotbarGrid,
                hotbarSlot,
                Split: false));
        }
    }

    private int PressedHotbarSlot()
    {
        for (var index = 0; index < InputActions.Hotbar.Length; index++)
        {
            if (_inputState.WasPressed(InputActions.Hotbar[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private void CloseOverlayAndItemWindows()
    {
        _screens.QuestLogOpen = false;
        _screens.Get<CombatLogWindow>().IsOpen = false;
        _screens.PartyOpen = false;
        _screens.TradeOpen = false;
        _screens.Get<SettingsWindow>().IsOpen = false;
        _screens.KeyBindingsOpen = false;
        CloseItemWindows();
    }

    private void CloseItemWindows()
    {
        _screens.Shop = null;
        _screens.InventoryOpen = _screens.CharacterOpen = _screens.EquipmentOpen = false;
    }

    private void Stand()
    {
        if (_moving)
        {
            _moving = false;
            _ = _graph.Session.SendMoveAsync(Heading.None, run: false);
        }
    }

    private (Heading Heading, bool Run) HeldHeading(
        KeyboardState keyboard,
        GamePadState pad,
        bool itemWindows)
    {
        if (itemWindows)
        {
            // While a window is open the arrows and pad navigate it; only WASD/Shift still walk.
            int rawX = (keyboard.IsKeyDown(Keys.D) ? 1 : 0) - (keyboard.IsKeyDown(Keys.A) ? 1 : 0);
            int rawY = (keyboard.IsKeyDown(Keys.S) ? 1 : 0) - (keyboard.IsKeyDown(Keys.W) ? 1 : 0);
            bool rawRun = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
            return (MovementInput.ToHeading(rawX, rawY, 0f, 0f), rawRun);
        }

        int x = DigitalAxis(InputAction.MoveRight) - DigitalAxis(InputAction.MoveLeft);
        int y = DigitalAxis(InputAction.MoveDown) - DigitalAxis(InputAction.MoveUp);
        bool run = _inputState.IsDown(InputAction.Run);
        InputSample sample = _inputState.Current;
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
        InputActionMap map = _inputState.Map;
        InputSample sample = _inputState.Current;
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
        if (Nearest(EntityKind.Npc) is { } npc)
        {
            _screens.Send(() => _graph.Session.InteractAsync(npc.Key));
        }
    }

    private bool RunModuleBindings(KeyboardState keyboard)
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
                && keyboard.IsKeyDown(key)
                && _previous.IsKeyUp(key)
                && binding.TryRun(in context, _graph.Session))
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

    private ReplicaEntity? Nearest(params EntityKind[] kinds)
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
            if (corpse || entity.Key == self.Key || !kinds.Contains(entity.Kind))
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

    private void Capture(string path)
    {
        var width = GraphicsDevice.PresentationParameters.BackBufferWidth;
        var height = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height];
        GraphicsDevice.GetBackBufferData(pixels);
        using var texture = new Texture2D(GraphicsDevice, width, height);
        texture.SetData(pixels);
        try
        {
            using FileStream file = File.Create(path);
            texture.SaveAsPng(file, width, height);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _captureFailure = $"The screenshot was not written: {exception.Message}";
        }
    }
}
