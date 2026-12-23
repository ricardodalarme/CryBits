using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Content.Definitions;

namespace CryBits.Client;

/// <summary>The sign-in, sign-up and character screens.</summary>
public sealed partial class ClientScreens
{
    private enum NewAccountProblem : byte
    {
        None,
        UserName,
        Password,
        Mismatch,
    }

    private int _class;
    private int _look;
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
            NewAccountProblem.UserName => Local(
                "ui.register.user_name",
                "The user name needs 3 or more letters, digits or underscores."),
            NewAccountProblem.Password => Local(
                "ui.register.password",
                "The password needs 8 or more characters."),
            NewAccountProblem.Mismatch => Local(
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
        var action = Screen switch
        {
            "Login" => "client.login",
            "Register" => "client.register",
            "Recover" => "client.recover",
            "Characters" => "client.create_character",
            "Account" => "client.change_password",
            _ => null,
        };
        if (action is not null)
        {
            Bindings.Actions[action]();
        }
    }

    // Transport and handshake failures read like logs; a player needs to know what to do.
    private string Friendly(string error) =>
        error.Contains("unreachable", StringComparison.OrdinalIgnoreCase)
            ? Local(
                "ui.connection.unreachable",
                "The server is not answering. Check that it is running, then try again.")
            : error.Contains("credential", StringComparison.OrdinalIgnoreCase)
                || error.Contains("protocol error", StringComparison.OrdinalIgnoreCase)
                ? Local("ui.connection.bad_credentials", "Wrong user name or password.")
                : error;

    private void BindMenus(InterfaceBindings b)
    {
        b.Values["client.status"] = () => Status;
        b.Actions["client.login"] = () =>
        {
            var (user, password) = Credentials();
            if (user.Length == 0 || password.Length == 0)
            {
                Status = Local("ui.login.empty", "Type your user name and password.");
                return;
            }

            LogIn(user, password);
        };
        b.Actions["client.show_register"] = () => Open("Register");
        b.Actions["client.show_login"] = () => Open("Login");
        b.Actions["client.show_recover"] = () => Open("Recover");
        b.Actions["client.show_account"] = () => Open("Account");
        b.Actions["client.show_characters"] = () => Open("Characters");
        b.Actions["client.register"] = Register;
        b.Actions["client.recover"] = RecoverAccount;
        b.Actions["client.change_password"] = ChangePassword;
        b.Actions["client.delete_account"] = DeleteAccount;
        b.Actions["client.create_character"] = CreateCharacter;
        b.Actions["client.delete_character"] = DeleteCharacter;
        b.Actions["client.play"] = () => Play();
        b.Actions["client.logout"] = () =>
        {
            if (InCombat && Content.Rules.FairPlay.LingerInCombat)
            {
                var why = Format(
                    "ui.fight.logout_blocked",
                    "In combat: wait {0}s before logging out.",
                    CombatSecondsLeft);
                Log(why);
                Announce(why);
                return;
            }

            Run(async () =>
            {
                ClearCombat();
                await _session.DisconnectAsync();
                Open("Login");
            });
        };
        b.Lists["client.characters"] = () => [.. _characters.Select((c, index) => new ListEntry(
            Format(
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
            }))];
        b.Lists["client.classes"] = () => [.. Classes.Select((c, index) => new ListEntry(
            $"{(index == _class ? "> " : string.Empty)}{Text(c.Name)}",
            () =>
            {
                _class = index;
                _look = 0;
            }))];
        b.Lists["client.looks"] = () =>
        {
            if (SelectedClass is not { Looks.Length: > 0 } chosen)
            {
                return [new ListEntry(Local("ui.characters.no_look", "Default look"), () => { })];
            }

            return [.. chosen.Looks.Select((look, index) => new ListEntry(
                $"{(index == _look ? "> " : string.Empty)}{Text(look.Name)}",
                () => _look = index))];
        };
        b.Values["client.class_info"] = () => SelectedClass is { } chosen
            ? (chosen.Description is { } about ? Text(about) + "\n" : string.Empty)
                + Format(
                    "ui.characters.class_stats",
                    "Health {0}   Mana {1}",
                    chosen.BaseVitals.MaxHp,
                    chosen.BaseVitals.MaxMp)
            : string.Empty;
        b.Values["screen.login.title"] = () => Local("ui.screen.login.title", "CryBits");
        b.Values["screen.login.username"] = () => Local("ui.screen.login.username", "User name");
        b.Values["screen.login.password"] = () => Local("ui.screen.login.password", "Password");
        b.Values["screen.login.login"] = () => Local("ui.screen.login.login", "Log in");
        b.Values["screen.login.register"] = () => Local("ui.screen.login.register", "Create account");
        b.Values["screen.login.recover"] = () => Local("ui.screen.login.recover", "Forgot password");
        b.Values["screen.recover.title"] = () => Local("ui.screen.recover.title", "Recover account");
        b.Values["screen.recover.username"] = () =>
            Local("ui.screen.recover.username", "User name");
        b.Values["screen.recover.code"] = () =>
            Local("ui.screen.recover.code", "Recovery code (leave blank to use email)");
        b.Values["screen.recover.password"] = () =>
            Local("ui.screen.recover.password", "New password (8 or more characters)");
        b.Values["screen.recover.confirm"] = () =>
            Local("ui.screen.recover.confirm", "New password again");
        b.Values["screen.recover.submit"] = () =>
            Local("ui.screen.recover.submit", "Reset password");
        b.Values["screen.recover.back"] = () => Local("ui.screen.recover.back", "Back");
        b.Values["screen.account.title"] = () => Local("ui.screen.account.title", "Account");
        b.Values["screen.account.current"] = () =>
            Local("ui.screen.account.current", "Current password");
        b.Values["screen.account.password"] = () =>
            Local("ui.screen.account.password", "New password (8 or more characters)");
        b.Values["screen.account.confirm"] = () =>
            Local("ui.screen.account.confirm", "New password again");
        b.Values["screen.account.change"] = () =>
            Local("ui.screen.account.change", "Change password");
        b.Values["screen.account.delete_hint"] = () =>
            Local("ui.screen.account.delete_hint", "Deleting removes the account and its data for good.");
        b.Values["screen.account.delete_password"] = () =>
            Local("ui.screen.account.delete_password", "Password");
        b.Values["screen.account.delete"] = () =>
            Local("ui.screen.account.delete", "Delete account");
        b.Values["screen.account.back"] = () => Local("ui.screen.account.back", "Back");
        b.Values["screen.register.title"] = () => Local("ui.screen.register.title", "Create an account");
        b.Values["screen.register.username"] = () =>
            Local("ui.screen.register.username", "User name (3 or more letters or digits)");
        b.Values["screen.register.password"] = () =>
            Local("ui.screen.register.password", "Password (8 or more characters)");
        b.Values["screen.register.confirm"] = () => Local("ui.screen.register.confirm", "Password again");
        b.Values["screen.register.email"] = () =>
            Local("ui.screen.register.email", "Email for recovery (optional)");
        b.Values["screen.register.create"] = () => Local("ui.screen.register.create", "Create");
        b.Values["screen.register.back"] = () => Local("ui.screen.register.back", "Back");
        b.Values["screen.characters.title"] = () =>
            Local("ui.screen.characters.title", "Your characters");
        b.Values["screen.characters.play"] = () => Local("ui.screen.characters.play", "Play");
        b.Values["screen.characters.delete"] = () => Local("ui.screen.characters.delete", "Delete");
        b.Values["screen.characters.new_title"] = () =>
            Local("ui.screen.characters.new_title", "New character");
        b.Values["screen.characters.name"] = () => Local("ui.screen.characters.name", "Name");
        b.Values["screen.characters.class"] = () => Local("ui.screen.characters.class", "Class");
        b.Values["screen.characters.look"] = () => Local("ui.screen.characters.look", "Look");
        b.Values["screen.characters.create"] = () =>
            Local("ui.screen.characters.create", "Create character");
        b.Values["screen.characters.account"] = () =>
            Local("ui.screen.characters.account", "Account");
        b.Values["screen.characters.logout"] = () => Local("ui.screen.characters.logout", "Log out");
    }

    private IReadOnlyList<ClassDefinition> Classes => [.. Content.Definitions.Classes.All];

    private ClassDefinition? SelectedClass => Classes.ElementAtOrDefault(_class);

    private LookDefinition? SelectedLook =>
        SelectedClass is { } chosen && _look >= 0 && _look < chosen.Looks.Length
            ? chosen.Looks[_look]
            : null;

    private string ClassName(string id) =>
        Classes.FirstOrDefault(c => c.Id.Value.ToString("D") == id) is { } found
            ? Text(found.Name)
            : Local("ui.characters.unknown_class", "Adventurer");

    private void Open(string screen)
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
            Status = Local(
                "ui.recover.user_name",
                "The user name needs 3 or more letters, digits or underscores.");
            return;
        }

        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.Password)
        {
            Status = Local("ui.recover.password", "The password needs 8 or more characters.");
            return;
        }

        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.Mismatch)
        {
            Status = Local("ui.recover.password_mismatch", "The two passwords are not the same.");
            return;
        }

        Run(async () =>
        {
            Status = Local("ui.recover.requesting", "Checking the recovery code...");
            ClientPasswordResetRequest request = await _session.RequestPasswordResetAsync(
                user,
                code.Length == 0 ? null : code);
            if (!request.Succeeded)
            {
                Status = Friendly(request.Error!);
                return;
            }

            if (string.IsNullOrEmpty(request.ResetToken))
            {
                Status = Local(
                    "ui.recover.email_sent",
                    "If that account has an email address, a recovery message was sent.");
                return;
            }

            Status = Local("ui.recover.resetting", "Setting the new password...");
            ClientCommandResult reset = await _session.ResetPasswordAsync(
                user,
                request.ResetToken,
                password);
            if (!reset.Succeeded)
            {
                Status = Friendly(reset.Error!);
                return;
            }

            Screen = "Login";
            Status = string.IsNullOrEmpty(request.NewRecoveryCode)
                ? Local("ui.recover.done", "Password reset. Log in with the new password.")
                : Format(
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
            Status = Local("ui.account.need_current", "Type your current password.");
            return;
        }

        if (password.Length < 8)
        {
            Status = Local("ui.account.password", "The new password needs 8 or more characters.");
            return;
        }

        if (password != again)
        {
            Status = Local("ui.account.password_mismatch", "The two passwords are not the same.");
            return;
        }

        Run(async () =>
        {
            Status = Local("ui.account.changing", "Changing the password...");
            ClientCommandResult result = await _session.ChangePasswordAsync(current, password);
            if (!result.Succeeded)
            {
                Status = Friendly(result.Error!);
                return;
            }

            Open("Login");
            Status = Local("ui.account.changed", "Password changed. Log in with the new password.");
        });
    }

    private void DeleteAccount()
    {
        var password = DeleteAccountPassword();
        if (password.Length == 0)
        {
            Status = Local("ui.account.need_delete_password", "Type your password first.");
            return;
        }

        if (!_confirmAccountDelete)
        {
            _confirmAccountDelete = true;
            Status = Local(
                "ui.account.confirm_delete",
                "Press Delete account again to remove the account and its data for good.");
            return;
        }

        _confirmAccountDelete = false;
        Run(async () =>
        {
            Status = Local("ui.account.deleting", "Deleting the account...");
            ClientCommandResult result = await _session.DeleteAccountAsync(password);
            if (!result.Succeeded)
            {
                Status = Friendly(result.Error!);
                return;
            }

            Open("Login");
            Status = Local("ui.account.deleted", "The account was deleted.");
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
            Status = Local("ui.register.email", "Type a valid email address, or leave it blank.");
            return;
        }

        Run(async () =>
        {
            Status = Local("ui.register.creating", "Creating the account...");
            IClientSessionCommands commands = _session;
            ClientCommandResult result = await commands.RegisterAsync(user, password, email);
            if (!result.Succeeded)
            {
                Status = Friendly(result.Error!);
                return;
            }

            Screen = "Login";
            Status = string.IsNullOrEmpty(result.RecoveryCode)
                ? Local("ui.register.created", "Account created. Log in to play.")
                : Format(
                    "ui.register.created_recovery",
                    "Account created. Recovery code (shown once): {0}. Log in to play.",
                    result.RecoveryCode);
        });
    }

    private void CreateCharacter()
    {
        var name = NewCharacterName().Trim();
        if (name.Length < 3)
        {
            Status = Local(
                "ui.characters.name_too_short",
                "A character name needs 3 or more letters or digits.");
            return;
        }

        Run(async () =>
        {
            ClientCommandResult result = await _session.CreateCharacterAsync(
                name,
                SelectedClass?.Id.Value ?? Guid.Empty,
                SelectedLook?.Id.Value ?? Guid.Empty);
            Status = result.Succeeded
                ? Format("ui.characters.ready", "{0} is ready. Press Play.", name)
                : result.Error!;
            await RefreshCharactersAsync();
            if (result.Succeeded)
            {
                _character = Math.Max(0, _characters.ToList().FindIndex(c => c.Name == name));
            }
        });
    }

    private void DeleteCharacter()
    {
        if (_characters.ElementAtOrDefault(_character) is not { } chosen)
        {
            Status = Local("ui.characters.none_to_delete", "There is no character to delete.");
            return;
        }

        if (_confirmDelete != chosen.Id)
        {
            _confirmDelete = chosen.Id;
            Status = Format(
                "ui.characters.confirm_delete",
                "Press Delete again to delete {0} for good.",
                chosen.Name);
            return;
        }

        Run(async () =>
        {
            ClientCommandResult result = await _session.DeleteCharacterAsync(chosen.Id);
            _confirmDelete = null;
            Status = result.Succeeded
                ? Format("ui.characters.deleted", "{0} was deleted.", chosen.Name)
                : result.Error!;
            await RefreshCharactersAsync();
        });
    }
}
