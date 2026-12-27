using CryBits.Client.Combat;
using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Networking.Errors;
using Gum.DataTypes;
using Gum.GueDeriving;
using Gum.Managers;

namespace CryBits.Client.Screens.Menus;

/// <summary>The sign-in, sign-up, recovery, account and character screens.</summary>
public sealed class MenusWindow(ScreenContext context) : ClientWindow(context)
{
    private CombatState Combat => Context.Game.Combat;

    private readonly ClassPicker _picker = context.Shared(static c => new ClassPicker(c));
    private Func<Task>? _pending;

    private Task _running = Task.CompletedTask;

    // Art pixels around a character, so a held item is not cut off.
    private const int RowPortraitSize = 20;
    private const int PreviewSize = 24;

    private SpriteRuntime? _preview;
    private GumInterface? _ui;

    private IReadOnlyList<AccountCharacter> _characters = [];

    private int _character;

    private string _status = string.Empty;

    private ClientScreen Screen
    {
        get => Context.Screen;
        set => Context.Screen = value;
    }

    /// <summary>The message of the menu screens.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (!string.Equals(_status, value, StringComparison.Ordinal))
            {
                _status = value;
                Context.Changed();
            }
        }
    }

    /// <summary>The user name typed on the login screen.</summary>
    public Func<(string User, string Password)> Credentials { get; set; } = () => (string.Empty, string.Empty);

    /// <summary>The password typed a second time on the register screen.</summary>
    public Func<string> ConfirmPassword { get; set; } = () => string.Empty;

    /// <summary>The optional recovery email address typed on the register screen.</summary>
    public Func<string> RegistrationEmail { get; set; } = () => string.Empty;

    /// <summary>The values typed on the recover screen: user name, recovery code (blank for email), new password, repeated password.</summary>
    public Func<(string User, string Code, string Password, string Again)> RecoveryInputs { get; set; } =
        () => (string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>The values typed on the account screen: current password, new password, repeated password.</summary>
    public Func<(string Current, string New, string Again)> ChangePasswordInputs { get; set; } =
        () => (string.Empty, string.Empty, string.Empty);

    /// <summary>The password typed to delete the signed-in account.</summary>
    public Func<string> DeleteAccountPassword { get; set; } = () => string.Empty;

    /// <summary>The name typed for a new character.</summary>
    public Func<string> NewCharacterName { get; set; } = () => string.Empty;

    /// <summary>Empties the name box of the character screen once its name has been used.</summary>
    public Action ClearNewCharacterName { get; set; } = () => { };

    private enum NewAccountProblem : byte
    {
        None,
        UserName,
        Password,
        Mismatch,
    }

    private string? _confirmDelete;
    private bool _confirmAccountDelete;

    /// <summary>What is wrong with a new account, or <see langword="null"/> when the server may be asked.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="again">The password typed a second time.</param>
    public static string? CheckNewAccount(string user, string password, string again)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);

        return NewAccountProblemFor(user, password, again) switch
        {
            NewAccountProblem.UserName => "The user name needs 3 or more letters, digits or underscores.",
            NewAccountProblem.Password => "The password needs 8 or more characters.",
            NewAccountProblem.Mismatch => "The two passwords are not the same.",
            _ => null,
        };
    }

    private string? CheckNewAccountText(string user, string password, string again)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);

        return NewAccountProblemFor(user, password, again) switch
        {
            NewAccountProblem.UserName => Context.Texts.Local(
                "ui.register.user_name",
                "The user name needs 3 or more letters, digits or underscores."),
            NewAccountProblem.Password => Context.Texts.Local(
                "ui.register.password",
                "The password needs 8 or more characters."),
            NewAccountProblem.Mismatch => Context.Texts.Local(
                "ui.register.password_mismatch",
                "The two passwords are not the same."),
            _ => null,
        };
    }

    private static NewAccountProblem NewAccountProblemFor(string user, string password, string again) =>
        user.Length < 3 || !user.All(c => char.IsLetterOrDigit(c) || c == '_')
            ? NewAccountProblem.UserName
            : password.Length < 8 ? NewAccountProblem.Password
            : password != again ? NewAccountProblem.Mismatch
            : NewAccountProblem.None;

    private static bool IsValidEmail(string email)
    {
        var at = email.IndexOf('@');
        return email.Length <= 254
            && at > 0
            && at == email.LastIndexOf('@')
            && at < email.Length - 1
            && email.Contains('.', StringComparison.Ordinal)
            && !email.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character));
    }

    /// <summary>Does what Enter means on the screen on display.</summary>
    public void Submit()
    {
        Action? action = Screen switch
        {
            ClientScreen.Login => LogInFromForm,
            ClientScreen.Register => Register,
            ClientScreen.Recover => RecoverAccount,
            ClientScreen.Characters => CreateCharacter,
            ClientScreen.Account => ChangePassword,
            _ => null,
        };
        action?.Invoke();
    }

    private void LogInFromForm()
    {
        var (user, password) = Credentials();
        if (user.Length == 0 || password.Length == 0)
        {
            Status = Context.Texts.Local("ui.login.empty", "Type your user name and password.");
            return;
        }

        LogIn(user, password);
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
                RegistrationEmail = () => ui.TextBox("Email").Text ?? string.Empty;
            }

            ui.TextBox("Username").IsFocused = true;
        }
        else if (screen == nameof(ClientScreen.Recover))
        {
            RecoveryInputs = () => (
                ui.TextBox("RecoverUsername").Text ?? string.Empty,
                ui.TextBox("RecoveryCode").Text ?? string.Empty,
                ui.PasswordBox("RecoverPassword").Password ?? string.Empty,
                ui.PasswordBox("RecoverConfirm").Password ?? string.Empty);
            ui.TextBox("RecoverUsername").IsFocused = true;
        }
        else if (screen == nameof(ClientScreen.Account))
        {
            ChangePasswordInputs = () => (
                ui.PasswordBox("CurrentPassword").Password ?? string.Empty,
                ui.PasswordBox("NewPassword").Password ?? string.Empty,
                ui.PasswordBox("NewConfirm").Password ?? string.Empty);
            DeleteAccountPassword = () =>
                ui.PasswordBox("DeletePassword").Password ?? string.Empty;
            ui.PasswordBox("CurrentPassword").IsFocused = true;
        }
        else if (screen == nameof(ClientScreen.Characters))
        {
            NewCharacterName = () => ui.TextBox("CharacterName").Text ?? string.Empty;
            ClearNewCharacterName = () => ui.TextBox("CharacterName").Text = string.Empty;
            ShowPreview(ui);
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
                Status = failure.GetBaseException().Message;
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
    public override void Bind(InterfaceBindings b)
    {
        b.Values["client.status"] = () => Status;
        b.Actions["client.login"] = LogInFromForm;
        b.Actions["client.show_register"] = () => Open(ClientScreen.Register);
        b.Actions["client.show_login"] = () => Open(ClientScreen.Login);
        b.Actions["client.show_recover"] = () => Open(ClientScreen.Recover);
        b.Actions["client.show_account"] = () => Open(ClientScreen.Account);
        b.Actions["client.show_characters"] = () => Open(ClientScreen.Characters);
        b.Actions["client.register"] = Register;
        b.Actions["client.recover"] = RecoverAccount;
        b.Actions["client.change_password"] = ChangePassword;
        b.Actions["client.delete_account"] = DeleteAccount;
        b.Actions["client.create_character"] = CreateCharacter;
        b.Actions["client.delete_character"] = DeleteCharacter;
        b.Actions["client.play"] = () => Play();
        b.Actions["client.logout"] = () =>
        {
            if (Combat.InCombat && Context.Content.Rules.FairPlay.LingerInCombat)
            {
                var why = Context.Texts.Format(
                    "ui.fight.logout_blocked",
                    "In combat: wait {0}s before logging out.",
                    Combat.SecondsLeft);
                Context.Log.Add(why);
                Context.Log.Announce(why);
                return;
            }

            Run(async () =>
            {
                await Context.Session.DisconnectAsync();
                Context.NewGame();
                Open(ClientScreen.Login);
            });
        };
        b.Lists["client.characters"] = () => [.. _characters.Select((c, index) => new ListEntry(
            Context.Texts.Format(
                "ui.characters.row",
                "{0}{1}  -  {2}, level {3}",
                index == _character ? "> " : string.Empty,
                c.Name,
                ClassName(c.ClassId),
                c.Level),
            () =>
            {
                _character = index;
                _confirmDelete = null;
            },
            Portrait: new Portrait(
                Guid.TryParse(c.ClassId, out var classId) ? classId : Guid.Empty,
                c.LookId,
                c.Equipment,
                RowPortraitSize)))];
        b.Values["screen.login.title"] = () => Context.Texts.Local("ui.screen.login.title", "CryBits");
        b.Values["screen.login.username"] = () => Context.Texts.Local("ui.screen.login.username", "User name");
        b.Values["screen.login.password"] = () => Context.Texts.Local("ui.screen.login.password", "Password");
        b.Values["screen.login.login"] = () => Context.Texts.Local("ui.screen.login.login", "Log in");
        b.Values["screen.login.register"] = () => Context.Texts.Local("ui.screen.login.register", "Create account");
        b.Values["screen.login.recover"] = () => Context.Texts.Local("ui.screen.login.recover", "Forgot password");
        b.Values["screen.recover.title"] = () => Context.Texts.Local("ui.screen.recover.title", "Recover account");
        b.Values["screen.recover.username"] = () =>
            Context.Texts.Local("ui.screen.recover.username", "User name");
        b.Values["screen.recover.code"] = () =>
            Context.Texts.Local("ui.screen.recover.code", "Recovery code (leave blank to use email)");
        b.Values["screen.recover.password"] = () =>
            Context.Texts.Local("ui.screen.recover.password", "New password (8 or more characters)");
        b.Values["screen.recover.confirm"] = () =>
            Context.Texts.Local("ui.screen.recover.confirm", "New password again");
        b.Values["screen.recover.submit"] = () =>
            Context.Texts.Local("ui.screen.recover.submit", "Reset password");
        b.Values["screen.recover.back"] = () => Context.Texts.Local("ui.screen.recover.back", "Back");
        b.Values["screen.account.title"] = () => Context.Texts.Local("ui.screen.account.title", "Account");
        b.Values["screen.account.current"] = () =>
            Context.Texts.Local("ui.screen.account.current", "Current password");
        b.Values["screen.account.password"] = () =>
            Context.Texts.Local("ui.screen.account.password", "New password (8 or more characters)");
        b.Values["screen.account.confirm"] = () =>
            Context.Texts.Local("ui.screen.account.confirm", "New password again");
        b.Values["screen.account.change"] = () =>
            Context.Texts.Local("ui.screen.account.change", "Change password");
        b.Values["screen.account.delete_hint"] = () =>
            Context.Texts.Local("ui.screen.account.delete_hint", "Deleting removes the account and its data for good.");
        b.Values["screen.account.delete_password"] = () =>
            Context.Texts.Local("ui.screen.account.delete_password", "Password");
        b.Values["screen.account.delete"] = () =>
            Context.Texts.Local("ui.screen.account.delete", "Delete account");
        b.Values["screen.account.back"] = () => Context.Texts.Local("ui.screen.account.back", "Back");
        b.Values["screen.register.title"] = () => Context.Texts.Local("ui.screen.register.title", "Create an account");
        b.Values["screen.register.username"] = () =>
            Context.Texts.Local("ui.screen.register.username", "User name (3 or more letters or digits)");
        b.Values["screen.register.password"] = () =>
            Context.Texts.Local("ui.screen.register.password", "Password (8 or more characters)");
        b.Values["screen.register.confirm"] = () => Context.Texts.Local("ui.screen.register.confirm", "Password again");
        b.Values["screen.register.email"] = () =>
            Context.Texts.Local("ui.screen.register.email", "Email for recovery (optional)");
        b.Values["screen.register.create"] = () => Context.Texts.Local("ui.screen.register.create", "Create");
        b.Values["screen.register.back"] = () => Context.Texts.Local("ui.screen.register.back", "Back");
        b.Values["screen.characters.title"] = () =>
            Context.Texts.Local("ui.screen.characters.title", "Your characters");
        b.Values["screen.characters.play"] = () => Context.Texts.Local("ui.screen.characters.play", "Play");
        b.Values["screen.characters.delete"] = () => Context.Texts.Local("ui.screen.characters.delete", "Delete");
        b.Values["screen.characters.new_title"] = () =>
            Context.Texts.Local("ui.screen.characters.new_title", "New character");
        b.Values["screen.characters.name"] = () => Context.Texts.Local("ui.screen.characters.name", "Name");
        b.Values["screen.characters.class"] = () => Context.Texts.Local("ui.screen.characters.class", "Class");
        b.Values["screen.characters.look"] = () => Context.Texts.Local("ui.screen.characters.look", "Look");
        b.Values["screen.characters.create"] = () =>
            Context.Texts.Local("ui.screen.characters.create", "Create character");
        b.Values["screen.characters.account"] = () =>
            Context.Texts.Local("ui.screen.characters.account", "Account");
        b.Values["screen.characters.logout"] = () => Context.Texts.Local("ui.screen.characters.logout", "Log out");
    }

    private string ClassName(string id) =>
        Context.Content.Definitions.Classes.Items.FirstOrDefault(c => c.Id.Value.ToString("D") == id) is { } found
            ? Context.Texts.Text(found.Name)
            : Context.Texts.Local("ui.characters.unknown_class", "Adventurer");

    private void Open(ClientScreen screen)
    {
        Status = string.Empty;
        _confirmDelete = null;
        _confirmAccountDelete = false;
        Screen = screen;
    }

    private void RecoverAccount()
    {
        var (user, code, password, again) = RecoveryInputs();
        user = user.Trim();
        code = code.Trim();
        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.UserName)
        {
            Status = Context.Texts.Local(
                "ui.recover.user_name",
                "The user name needs 3 or more letters, digits or underscores.");
            return;
        }

        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.Password)
        {
            Status = Context.Texts.Local("ui.recover.password", "The password needs 8 or more characters.");
            return;
        }

        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.Mismatch)
        {
            Status = Context.Texts.Local("ui.recover.password_mismatch", "The two passwords are not the same.");
            return;
        }

        Run(async () =>
        {
            Status = Context.Texts.Local("ui.recover.requesting", "Checking the recovery code...");
            ClientPasswordResetRequest request = await Context.Session.Accounts.RequestPasswordResetAsync(
                user,
                code.Length == 0 ? null : code);
            if (!request.Succeeded)
            {
                Status = Context.Texts.Friendly(request.Error!);
                return;
            }

            if (string.IsNullOrEmpty(request.ResetToken))
            {
                Status = Context.Texts.Local(
                    "ui.recover.email_sent",
                    "If that account has an email address, a recovery message was sent.");
                return;
            }

            Status = Context.Texts.Local("ui.recover.resetting", "Setting the new password...");
            ClientCommandResult reset = await Context.Session.Accounts.ResetPasswordAsync(
                user,
                request.ResetToken,
                password);
            if (!reset.Succeeded)
            {
                Status = Context.Texts.Friendly(reset.Error!);
                return;
            }

            Screen = ClientScreen.Login;
            Status = string.IsNullOrEmpty(request.NewRecoveryCode)
                ? Context.Texts.Local("ui.recover.done", "Password reset. Log in with the new password.")
                : Context.Texts.Format(
                    "ui.recover.done_code",
                    "Password reset. New recovery code (shown once): {0}. Log in.",
                    request.NewRecoveryCode);
        });
    }

    private void ChangePassword()
    {
        var (current, password, again) = ChangePasswordInputs();
        if (current.Length == 0)
        {
            Status = Context.Texts.Local("ui.account.need_current", "Type your current password.");
            return;
        }

        if (password.Length < 8)
        {
            Status = Context.Texts.Local("ui.account.password", "The new password needs 8 or more characters.");
            return;
        }

        if (password != again)
        {
            Status = Context.Texts.Local("ui.account.password_mismatch", "The two passwords are not the same.");
            return;
        }

        Run(async () =>
        {
            Status = Context.Texts.Local("ui.account.changing", "Changing the password...");
            ClientCommandResult result = await Context.Session.Accounts.ChangePasswordAsync(current, password);
            if (!result.Succeeded)
            {
                Status = Context.Texts.Friendly(result.Error!);
                return;
            }

            Open(ClientScreen.Login);
            Status = Context.Texts.Local("ui.account.changed", "Password changed. Log in with the new password.");
        });
    }

    private void DeleteAccount()
    {
        var password = DeleteAccountPassword();
        if (password.Length == 0)
        {
            Status = Context.Texts.Local("ui.account.need_delete_password", "Type your password first.");
            return;
        }

        if (!_confirmAccountDelete)
        {
            _confirmAccountDelete = true;
            Status = Context.Texts.Local(
                "ui.account.confirm_delete",
                "Press Delete account again to remove the account and its data for good.");
            return;
        }

        _confirmAccountDelete = false;
        Run(async () =>
        {
            Status = Context.Texts.Local("ui.account.deleting", "Deleting the account...");
            ClientCommandResult result = await Context.Session.Accounts.DeleteAccountAsync(password);
            if (!result.Succeeded)
            {
                Status = Context.Texts.Friendly(result.Error!);
                return;
            }

            Open(ClientScreen.Login);
            Status = Context.Texts.Local("ui.account.deleted", "The account was deleted.");
        });
    }

    private void Register()
    {
        var (user, password) = Credentials();
        if (CheckNewAccountText(user, password, ConfirmPassword()) is { } wrong)
        {
            Status = wrong;
            return;
        }

        var email = RegistrationEmail().Trim();
        if (email.Length > 0 && !IsValidEmail(email))
        {
            Status = Context.Texts.Local("ui.register.email", "Type a valid email address, or leave it blank.");
            return;
        }

        Run(async () =>
        {
            Status = Context.Texts.Local("ui.register.creating", "Creating the account...");
            ClientAccounts commands = Context.Session.Accounts;
            ClientCommandResult result = await commands.RegisterAsync(user, password, email);
            if (!result.Succeeded)
            {
                Status = Context.Texts.Friendly(result.Error!);
                return;
            }

            try
            {
                await SignInAsync(user, password);
            }
            catch (Exception failure)
            {
                Status = failure.GetBaseException().Message;
            }

            // The code is shown once, so it goes wherever signing in ended, with why when it failed.
            bool signedIn = Screen == ClientScreen.Characters;
            string next = Status;
            if (!signedIn)
            {
                Screen = ClientScreen.Login;
            }

            string created = string.IsNullOrEmpty(result.RecoveryCode)
                ? Context.Texts.Local("ui.register.created", "Account created.")
                : Context.Texts.Format(
                    "ui.register.created_recovery",
                    "Account created. Recovery code (shown once): {0}.",
                    result.RecoveryCode);
            Status = next.Length == 0 ? created : created + " " + next;
        });
    }

    private void CreateCharacter()
    {
        var name = NewCharacterName().Trim();
        if (name.Length < 3)
        {
            Status = Context.Texts.Local(
                "ui.characters.name_too_short",
                "A character name needs 3 or more letters or digits.");
            return;
        }

        Run(async () =>
        {
            ClientCommandResult result = await Context.Session.Characters.CreateCharacterAsync(
                name,
                _picker.Class?.Id.Value ?? Guid.Empty,
                _picker.Look?.Id.Value ?? Guid.Empty);
            if (!result.Succeeded)
            {
                Status = result.Error!;
                return;
            }

            ClearNewCharacterName();
            await RefreshCharactersAsync();
            _character = Math.Max(0, _characters.ToList().FindIndex(c => c.Name == name));
            if (_characters.ElementAtOrDefault(_character) is { } created)
            {
                await EnterWorldAsync(created);
            }
        });
    }

    private void DeleteCharacter()
    {
        if (_characters.ElementAtOrDefault(_character) is not { } chosen)
        {
            Status = Context.Texts.Local("ui.characters.none_to_delete", "There is no character to delete.");
            return;
        }

        if (_confirmDelete != chosen.Id)
        {
            _confirmDelete = chosen.Id;
            Status = Context.Texts.Format(
                "ui.characters.confirm_delete",
                "Press Delete again to delete {0} for good.",
                chosen.Name);
            return;
        }

        Run(async () =>
        {
            ClientCommandResult result = await Context.Session.Characters.DeleteCharacterAsync(chosen.Id);
            _confirmDelete = null;
            Status = result.Succeeded
                ? Context.Texts.Format("ui.characters.deleted", "{0} was deleted.", chosen.Name)
                : result.Error!;
            await RefreshCharactersAsync();
        });
    }

    // Without this the world just freezes on screen when the server closes the session.
    private void LeaveIfDisconnected()
    {
        if (Screen == ClientScreen.Hud && !Context.Session.IsActive && _running.IsCompleted && _pending is null)
        {
            Run(async () =>
            {
                bool failed = Context.Session.Messages.ServerError == ProtocolErrorCode.Internal;
                await Context.Session.DisconnectAsync();
                Context.NewGame();
                Open(ClientScreen.Login);
                Status = failed
                    ? Context.Texts.Local(
                        "ui.connection.server_error",
                        "Something went wrong on the server and it disconnected you. Log in again.")
                    : Context.Texts.Local("ui.connection.lost", "You were disconnected from the server. Log in again.");
            });
        }
    }

    /// <summary>Signs in and moves to the character screen.</summary>
    public void LogIn(string user, string password) => Run(() => SignInAsync(user, password));

    private async Task SignInAsync(string user, string password)
    {
        Context.NewGame();
        Status = Context.Texts.Local("ui.login.signing_in", "Signing in...");
        ClientCommandResult result = await Context.Session.Accounts.LoginAsync(user, password);
        if (!result.Succeeded)
        {
            Status = Context.Texts.Friendly(result.Error!);
            return;
        }

        await RefreshCharactersAsync();
        Status = _characters.Count == 0
            ? Context.Texts.Local("ui.login.no_characters", "Create your first character.")
            : string.Empty;
        Screen = ClientScreen.Characters;
    }

    /// <summary>Enters the world with one character.</summary>
    /// <param name="name">The character name, or <see langword="null"/> for the selected one.</param>
    public void Play(string? name = null) => Run(async () =>
    {
        AccountCharacter? chosen = name is null
            ? _characters.ElementAtOrDefault(_character)
            : _characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (chosen is null)
        {
            Status = Context.Texts.Local("ui.login.choose_character", "Choose a character first.");
            return;
        }

        await EnterWorldAsync(chosen);
    });

    private async Task EnterWorldAsync(AccountCharacter chosen)
    {
        // Before asking: what the server tells on entry belongs to the new game.
        Context.NewGame();
        Status = Context.Texts.Local("ui.login.entering_world", "Entering the world...");
        ClientCommandResult result = await Context.Session.Characters.SelectCharacterAsync(chosen.Id);
        if (!result.Succeeded)
        {
            Status = result.Error!;
            return;
        }

        Status = string.Empty;
        Screen = ClientScreen.Hud;
    }

    private void Run(Func<Task> work)
    {
        if (_running.IsCompleted)
        {
            _pending = work;
        }
    }

    private async Task RefreshCharactersAsync()
    {
        CharacterListResult list = await Context.Session.Characters.ListCharactersAsync();
        _characters = list.Characters;
        _character = Math.Clamp(_character, 0, Math.Max(0, _characters.Count - 1));
    }
}
