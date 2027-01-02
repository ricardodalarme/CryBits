using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Interface;
using CryBits.Client.Login;
using CryBits.Client.Screens;
using CryBits.Networking.Errors;
using Gum.DataTypes;
using Gum.GueDeriving;
using Gum.Managers;

namespace CryBits.Client.Menus;

/// <summary>The sign-in, sign-up, recovery, account and character screens.</summary>
public sealed class MenusWindow : ClientWindow
{
    private CombatState Combat => Context.State<CombatState>();

    private readonly ClassPicker _picker;
    private readonly LoginFlow _flow;
    private Func<Task>? _pending;
    private Task _running = Task.CompletedTask;

    // Art pixels around a character, so a held item is not cut off.
    private const int RowPortraitSize = 20;
    private const int PreviewSize = 24;

    private SpriteRuntime? _preview;
    private GumInterface? _ui;

    /// <summary>Creates the window.</summary>
    /// <param name="context">What every window can see.</param>
    public MenusWindow(ScreenContext context)
        : base(context)
    {
        _picker = context.Shared(static c => new ClassPicker(c));
        _flow = new LoginFlow(context.Session.Accounts, context.Session.Characters, new Host(this, context));
    }

    private ClientScreen Screen => Context.Screen;

    /// <summary>The message of the menu screens.</summary>
    public string Status => _flow.Status;

    /// <summary>The user name typed on the login screen.</summary>
    public Func<(string User, string Password)> Credentials { get; set; } = () => (string.Empty, string.Empty);

    /// <summary>The password typed a second time on the register screen.</summary>
    public Func<string> ConfirmPassword { get; set; } = () => string.Empty;

    /// <summary>The values typed on the recover screen: user name, recovery code, new password, repeated password.</summary>
    public Func<(string User, string Code, string Password, string Again)> RecoveryInputs { get; set; } =
        () => (string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>The values typed on the account screen: current password, new password, repeated password.</summary>
    public Func<(string Current, string New, string Again)> ChangePasswordInputs { get; set; } =
        () => (string.Empty, string.Empty, string.Empty);

    /// <summary>The password typed to delete the signed-in account.</summary>
    public Func<string> DeleteAccountPassword { get; set; } = () => string.Empty;

    /// <summary>The name typed for a new character.</summary>
    public Func<string> NewCharacterName { get; set; } = () => string.Empty;

    /// <summary>Empties the name box of the creation screen once its name has been used.</summary>
    public Action ClearNewCharacterName { get; set; } = () => { };

    /// <summary>What is wrong with a new account, or <see langword="null"/> when the server may be asked.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="again">The password typed a second time.</param>
    public static string? CheckNewAccount(string user, string password, string again) =>
        LoginFlow.CheckNewAccount(user, password, again);

    /// <summary>Does what Enter means on the screen on display.</summary>
    public void Submit()
    {
        switch (Screen)
        {
            case ClientScreen.Login:
                var (user, password) = Credentials();
                _flow.LogInFromForm(user, password);
                break;
            case ClientScreen.Register:
                var (name, secret) = Credentials();
                _flow.Register(name, secret, ConfirmPassword());
                break;
            case ClientScreen.Recover:
                var (recoverUser, code, newPassword, again) = RecoveryInputs();
                _flow.Recover(recoverUser, code, newPassword, again);
                break;
            case ClientScreen.CreateCharacter:
                _flow.CreateCharacter(
                    NewCharacterName(),
                    _picker.Class?.Id.Value ?? Guid.Empty,
                    _picker.Look?.Id.Value ?? Guid.Empty,
                    ClearNewCharacterName
                );
                break;
            case ClientScreen.Account:
                var (current, changed, repeated) = ChangePasswordInputs();
                _flow.ChangePassword(current, changed, repeated);
                break;
        }
    }

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _preview = null;
        _ui = null;
        if (screen is nameof(ClientScreen.Login) or nameof(ClientScreen.Register))
        {
            Credentials = () =>
                (ui.TextBox("Username").Text ?? string.Empty, ui.PasswordBox("Password").Password ?? string.Empty);
            if (screen == nameof(ClientScreen.Register))
            {
                ConfirmPassword = () => ui.PasswordBox("Confirm").Password ?? string.Empty;
            }

            ui.TextBox("Username").IsFocused = true;
        }
        else if (screen == nameof(ClientScreen.Recover))
        {
            RecoveryInputs = () =>
                (
                    ui.TextBox("RecoverUsername").Text ?? string.Empty,
                    ui.TextBox("RecoveryCode").Text ?? string.Empty,
                    ui.PasswordBox("RecoverPassword").Password ?? string.Empty,
                    ui.PasswordBox("RecoverConfirm").Password ?? string.Empty
                );
            ui.TextBox("RecoverUsername").IsFocused = true;
        }
        else if (screen == nameof(ClientScreen.Account))
        {
            ChangePasswordInputs = () =>
                (
                    ui.PasswordBox("CurrentPassword").Password ?? string.Empty,
                    ui.PasswordBox("NewPassword").Password ?? string.Empty,
                    ui.PasswordBox("NewConfirm").Password ?? string.Empty
                );
            DeleteAccountPassword = () => ui.PasswordBox("DeletePassword").Password ?? string.Empty;
            ui.PasswordBox("CurrentPassword").IsFocused = true;
        }
        else if (screen == nameof(ClientScreen.CreateCharacter))
        {
            NewCharacterName = () => ui.TextBox("CharacterName").Text ?? string.Empty;
            ClearNewCharacterName = () => ui.TextBox("CharacterName").Text = string.Empty;
            ShowPreview(ui);
            ui.TextBox("CharacterName").IsFocused = true;
        }
    }

    // A game whose screen has no LookPreview element shows no preview.
    private void ShowPreview(GumInterface ui)
    {
        if (ui.ElementOrNull("LookPreview") is not { } canvas)
        {
            return;
        }

        _preview = new SpriteRuntime
        {
            Name = "LookPreviewSurface",
            Width = 0,
            WidthUnits = DimensionUnitType.RelativeToParent,
            Height = 0,
            HeightUnits = DimensionUnitType.RelativeToParent,
            TextureAddress = TextureAddress.EntireTexture,
            Visible = false,
        };
        canvas.Children.Add(_preview);
        _ui = ui;
        UpdatePreview();
    }

    // A new character wears nothing yet: this is what the world shows on the first entry.
    private void UpdatePreview()
    {
        if (_preview is null || _ui is null)
        {
            return;
        }

        var picture = _picker.Class is { } chosen
            ? _ui.Picture(new Portrait(chosen.Id.Value, _picker.Look?.Id.Value ?? Guid.Empty, [], PreviewSize))
            : null;
        _preview.Texture = picture;
        _preview.Visible = picture is not null;
    }

    /// <inheritdoc />
    public override void BeginFrame()
    {
        LeaveIfDisconnected();
        UpdatePreview();

        if (_running.IsCompleted)
        {
            if (_running.Exception is { } failure)
            {
                _flow.Report(failure.GetBaseException().Message);
                _running = Task.CompletedTask;
            }

            if (_pending is { } next)
            {
                _pending = null;
                _running = Context.Requests.Run(next);
            }
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["client.status"] = () => Status;
        bindings.Actions["client.login"] = () =>
        {
            var (user, password) = Credentials();
            _flow.LogInFromForm(user, password);
        };
        bindings.Actions["client.show_register"] = () => Open(ClientScreen.Register);
        bindings.Actions["client.show_login"] = () => Open(ClientScreen.Login);
        bindings.Actions["client.show_recover"] = () => Open(ClientScreen.Recover);
        bindings.Actions["client.show_account"] = () => Open(ClientScreen.Account);
        bindings.Actions["client.show_characters"] = () => Open(ClientScreen.Characters);
        bindings.Actions["client.show_create_character"] = () => Open(ClientScreen.CreateCharacter);
        bindings.Actions["client.register"] = () =>
        {
            var (user, password) = Credentials();
            _flow.Register(user, password, ConfirmPassword());
        };
        bindings.Actions["client.recover"] = () =>
        {
            var (user, code, password, again) = RecoveryInputs();
            _flow.Recover(user, code, password, again);
        };
        bindings.Actions["client.change_password"] = () =>
        {
            var (current, password, again) = ChangePasswordInputs();
            _flow.ChangePassword(current, password, again);
        };
        bindings.Actions["client.delete_account"] = () => _flow.DeleteAccount(DeleteAccountPassword());
        bindings.Actions["client.create_character"] = () =>
            _flow.CreateCharacter(
                NewCharacterName(),
                _picker.Class?.Id.Value ?? Guid.Empty,
                _picker.Look?.Id.Value ?? Guid.Empty,
                ClearNewCharacterName
            );
        bindings.Actions["client.delete_character"] = _flow.DeleteCharacter;
        bindings.Actions["client.play"] = () => _flow.Play();
        bindings.Actions["client.logout"] = () =>
        {
            if (Combat.InCombat && Context.Content.Rules.FairPlay.LingerInCombat)
            {
                var why = Context.Texts.Format(
                    "ui.fight.logout_blocked",
                    "In combat: wait {0}s before logging out.",
                    Combat.SecondsLeft
                );
                Context.State<ChatLog>().Add(why);
                Context.State<ChatLog>().Announce(why);
                return;
            }

            Run(async () =>
            {
                await Context.Session.DisconnectAsync();
                Context.NewGame();
                Open(ClientScreen.Login);
            });
        };
        bindings.Lists["client.characters"] = () =>
            [
                .. _flow.Characters.Select(
                    (c, index) =>
                        new ListEntry(
                            Context.Texts.Format(
                                "ui.characters.row",
                                "{0}{1}  -  {2}, level {3}",
                                index == _flow.Selected ? "> " : string.Empty,
                                c.Name,
                                ClassName(c.ClassId),
                                c.Level
                            ),
                            () => _flow.Select(index),
                            Portrait: new Portrait(
                                Guid.TryParse(c.ClassId, out var classId) ? classId : Guid.Empty,
                                c.LookId,
                                c.Equipment,
                                RowPortraitSize
                            )
                        )
                ),
            ];
        bindings.Values["screen.login.title"] = () => Context.Texts.Local("ui.screen.login.title", "CryBits");
        bindings.Values["screen.login.username"] = () => Context.Texts.Local("ui.screen.login.username", "User name");
        bindings.Values["screen.login.password"] = () => Context.Texts.Local("ui.screen.login.password", "Password");
        bindings.Values["screen.login.login"] = () => Context.Texts.Local("ui.screen.login.login", "Log in");
        bindings.Values["screen.login.register"] = () =>
            Context.Texts.Local("ui.screen.login.register", "Create account");
        bindings.Values["screen.login.recover"] = () =>
            Context.Texts.Local("ui.screen.login.recover", "Forgot password");
        bindings.Values["screen.recover.title"] = () =>
            Context.Texts.Local("ui.screen.recover.title", "Recover account");
        bindings.Values["screen.recover.username"] = () =>
            Context.Texts.Local("ui.screen.recover.username", "User name");
        bindings.Values["screen.recover.code"] = () => Context.Texts.Local("ui.screen.recover.code", "Recovery code");
        bindings.Values["screen.recover.password"] = () =>
            Context.Texts.Local("ui.screen.recover.password", "New password (8 or more characters)");
        bindings.Values["screen.recover.confirm"] = () =>
            Context.Texts.Local("ui.screen.recover.confirm", "New password again");
        bindings.Values["screen.recover.submit"] = () =>
            Context.Texts.Local("ui.screen.recover.submit", "Reset password");
        bindings.Values["screen.recover.back"] = () => Context.Texts.Local("ui.screen.recover.back", "Back");
        bindings.Values["screen.account.title"] = () => Context.Texts.Local("ui.screen.account.title", "Account");
        bindings.Values["screen.account.current"] = () =>
            Context.Texts.Local("ui.screen.account.current", "Current password");
        bindings.Values["screen.account.password"] = () =>
            Context.Texts.Local("ui.screen.account.password", "New password (8 or more characters)");
        bindings.Values["screen.account.confirm"] = () =>
            Context.Texts.Local("ui.screen.account.confirm", "New password again");
        bindings.Values["screen.account.change"] = () =>
            Context.Texts.Local("ui.screen.account.change", "Change password");
        bindings.Values["screen.account.delete_hint"] = () =>
            Context.Texts.Local("ui.screen.account.delete_hint", "Deleting removes the account and its data for good.");
        bindings.Values["screen.account.delete_password"] = () =>
            Context.Texts.Local("ui.screen.account.delete_password", "Password");
        bindings.Values["screen.account.delete"] = () =>
            Context.Texts.Local("ui.screen.account.delete", "Delete account");
        bindings.Values["screen.account.back"] = () => Context.Texts.Local("ui.screen.account.back", "Back");
        bindings.Values["screen.register.title"] = () =>
            Context.Texts.Local("ui.screen.register.title", "Create an account");
        bindings.Values["screen.register.username"] = () =>
            Context.Texts.Local("ui.screen.register.username", "User name (3 or more letters or digits)");
        bindings.Values["screen.register.password"] = () =>
            Context.Texts.Local("ui.screen.register.password", "Password (8 or more characters)");
        bindings.Values["screen.register.confirm"] = () =>
            Context.Texts.Local("ui.screen.register.confirm", "Password again");
        bindings.Values["screen.register.create"] = () => Context.Texts.Local("ui.screen.register.create", "Create");
        bindings.Values["screen.register.back"] = () => Context.Texts.Local("ui.screen.register.back", "Back");
        bindings.Values["screen.characters.title"] = () =>
            Context.Texts.Local("ui.screen.characters.title", "Your characters");
        bindings.Values["screen.characters.play"] = () => Context.Texts.Local("ui.screen.characters.play", "Play");
        bindings.Values["screen.characters.delete"] = () =>
            Context.Texts.Local("ui.screen.characters.delete", "Delete");
        bindings.Values["screen.characters.new_title"] = () =>
            Context.Texts.Local("ui.screen.characters.new_title", "New character");
        bindings.Values["screen.characters.name"] = () => Context.Texts.Local("ui.screen.characters.name", "Name");
        bindings.Values["screen.characters.class"] = () => Context.Texts.Local("ui.screen.characters.class", "Class");
        bindings.Values["screen.characters.look"] = () => Context.Texts.Local("ui.screen.characters.look", "Look");
        bindings.Values["screen.characters.create"] = () =>
            Context.Texts.Local("ui.screen.characters.create", "Create character");
        bindings.Values["screen.characters.new"] = () =>
            Context.Texts.Local("ui.screen.characters.new", "New character");
        bindings.Values["screen.characters.back"] = () => Context.Texts.Local("ui.screen.characters.back", "Back");
        bindings.Values["screen.characters.account"] = () =>
            Context.Texts.Local("ui.screen.characters.account", "Account");
        bindings.Values["screen.characters.logout"] = () =>
            Context.Texts.Local("ui.screen.characters.logout", "Log out");
    }

    private string ClassName(string id) =>
        Context.Content.Definitions.Classes.Items.FirstOrDefault(c => c.Id.Value.ToString("D") == id) is { } found
            ? Context.Texts.Text(found.Name)
            : Context.Texts.Local("ui.characters.unknown_class", "Adventurer");

    private void Open(ClientScreen screen) => _flow.Open(StageOf(screen));

    // Without this the world just freezes on screen when the server closes the session.
    private void LeaveIfDisconnected()
    {
        if (Screen == ClientScreen.Hud && !Context.Session.IsActive && _running.IsCompleted && _pending is null)
        {
            _flow.LeaveIfDisconnected();
        }
    }

    /// <summary>Signs in and moves to the character list or to character creation.</summary>
    public void LogIn(string user, string password) => _flow.LogIn(user, password);

    /// <summary>Enters the world with one character.</summary>
    /// <param name="name">The character name, or <see langword="null"/> for the selected one.</param>
    public void Play(string? name = null) => _flow.Play(name);

    private void Run(Func<Task> work)
    {
        if (_running.IsCompleted)
        {
            _pending = work;
        }
    }

    private static LoginStage StageOf(ClientScreen screen) =>
        screen switch
        {
            ClientScreen.Login => LoginStage.Login,
            ClientScreen.Register => LoginStage.Register,
            ClientScreen.Recover => LoginStage.Recover,
            ClientScreen.Account => LoginStage.Account,
            ClientScreen.Characters => LoginStage.Characters,
            ClientScreen.CreateCharacter => LoginStage.CreateCharacter,
            _ => LoginStage.Hud,
        };

    private static ClientScreen ScreenOf(LoginStage stage) =>
        stage switch
        {
            LoginStage.Login => ClientScreen.Login,
            LoginStage.Register => ClientScreen.Register,
            LoginStage.Recover => ClientScreen.Recover,
            LoginStage.Account => ClientScreen.Account,
            LoginStage.Characters => ClientScreen.Characters,
            LoginStage.CreateCharacter => ClientScreen.CreateCharacter,
            _ => ClientScreen.Hud,
        };

    private sealed class Host(MenusWindow window, ScreenContext context) : ILoginFlowHost
    {
        public bool IsSessionActive => context.Session.IsActive;

        public bool ServerFailed => context.Session.Messages.ServerError == ProtocolErrorCode.Internal;

        public string Local(string key, string fallback) => context.Texts.Local(key, fallback);

        public string Format(string key, string fallback, params object[] arguments) =>
            context.Texts.Format(key, fallback, arguments);

        public string Friendly(string error) => context.Texts.Friendly(error);

        public void NewGame() => context.NewGame();

        public void Navigate(LoginStage stage) => context.Screen = ScreenOf(stage);

        public void Changed() => context.Changed();

        public void Run(Func<Task> work) => window.Run(work);

        public Task DisconnectAsync() => context.Session.DisconnectAsync();
    }
}
