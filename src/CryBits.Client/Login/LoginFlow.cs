namespace CryBits.Client.Login;

/// <summary>
/// The account and character flow behind the menu screens: sign-in, registration, recovery, account
/// changes, character creation and deletion, and entering the world. It touches no window, so it can be
/// tested with a host that records what it asks.
/// </summary>
public sealed class LoginFlow
{
    private readonly IAccountActions _accounts;
    private readonly ICharacterActions _characterActions;
    private readonly ILoginFlowHost _host;
    private readonly List<AccountCharacter> _characters = [];
    private string? _confirmDelete;
    private bool _confirmAccountDelete;

    /// <summary>Creates the flow.</summary>
    /// <param name="accounts">The account requests.</param>
    /// <param name="characters">The character requests.</param>
    /// <param name="host">The screen and texts the flow drives.</param>
    public LoginFlow(IAccountActions accounts, ICharacterActions characters, ILoginFlowHost host)
    {
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _characterActions = characters ?? throw new ArgumentNullException(nameof(characters));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>The stage on display.</summary>
    public LoginStage Stage { get; private set; } = LoginStage.Login;

    /// <summary>The message of the menu screens.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>The characters of the signed-in account.</summary>
    public IReadOnlyList<AccountCharacter> Characters => _characters;

    /// <summary>The index of the chosen character.</summary>
    public int Selected { get; private set; }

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

    /// <summary>Shows one stage and clears what the previous one was confirming.</summary>
    /// <param name="stage">The stage to show.</param>
    public void Open(LoginStage stage)
    {
        SetStatus(string.Empty);
        _confirmDelete = null;
        _confirmAccountDelete = false;
        Stage = stage;
        _host.Navigate(stage);
    }

    /// <summary>Chooses one of the characters on screen.</summary>
    /// <param name="index">Its index in <see cref="Characters"/>.</param>
    public void Select(int index)
    {
        Selected = index;
        _confirmDelete = null;
        _host.Changed();
    }

    /// <summary>Shows a failure from work the host ran.</summary>
    /// <param name="status">The message.</param>
    public void Report(string status) => SetStatus(status);

    /// <summary>Signs in from the login form, telling the player when a field is empty.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    public void LogInFromForm(string user, string password)
    {
        if (user.Length == 0 || password.Length == 0)
        {
            SetStatus(_host.Local("ui.login.empty", "Type your user name and password."));
            return;
        }

        LogIn(user, password);
    }

    /// <summary>
    /// Signs in and moves to the character list, or to character creation when the account has none.
    /// </summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    public void LogIn(string user, string password) => _host.Run(() => SignInAsync(user, password));

    /// <summary>Creates an account from the register form and signs in.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="again">The password typed a second time.</param>
    public void Register(string user, string password, string again)
    {
        if (CheckNewAccountText(user, password, again) is { } wrong)
        {
            SetStatus(wrong);
            return;
        }

        _host.Run(async () =>
        {
            SetStatus(_host.Local("ui.register.creating", "Creating the account..."));
            var result = await _accounts.RegisterAsync(user, password);
            if (!result.Succeeded)
            {
                SetStatus(_host.Friendly(result.Error!));
                return;
            }

            try
            {
                await SignInAsync(user, password);
            }
            catch (Exception failure)
            {
                SetStatus(failure.GetBaseException().Message);
            }

            // The code is shown once, so it goes wherever signing in ended, with why when it failed.
            var signedIn = Stage is LoginStage.Characters or LoginStage.CreateCharacter;
            var next = Status;
            if (!signedIn)
            {
                Stage = LoginStage.Login;
                _host.Navigate(LoginStage.Login);
            }

            var created = string.IsNullOrEmpty(result.RecoveryCode)
                ? _host.Local("ui.register.created", "Account created.")
                : _host.Format(
                    "ui.register.created_recovery",
                    "Account created. Recovery code (shown once): {0}.",
                    result.RecoveryCode
                );
            SetStatus(next.Length == 0 ? created : created + " " + next);
        });
    }

    /// <summary>Requests a reset code and sets the new password.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="code">The recovery code.</param>
    /// <param name="password">The new password.</param>
    /// <param name="again">The new password typed a second time.</param>
    public void Recover(string user, string code, string password, string again)
    {
        user = user.Trim();
        code = code.Trim();
        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.UserName)
        {
            SetStatus(
                _host.Local("ui.recover.user_name", "The user name needs 3 or more letters, digits or underscores.")
            );
            return;
        }

        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.Password)
        {
            SetStatus(_host.Local("ui.recover.password", "The password needs 8 or more characters."));
            return;
        }

        if (NewAccountProblemFor(user, password, again) is NewAccountProblem.Mismatch)
        {
            SetStatus(_host.Local("ui.recover.password_mismatch", "The two passwords are not the same."));
            return;
        }

        if (code.Length == 0)
        {
            SetStatus(_host.Local("ui.recover.need_code", "Type your recovery code."));
            return;
        }

        _host.Run(async () =>
        {
            SetStatus(_host.Local("ui.recover.requesting", "Checking the recovery code..."));
            var request = await _accounts.RequestPasswordResetAsync(user, code);
            if (!request.Succeeded)
            {
                SetStatus(_host.Friendly(request.Error!));
                return;
            }

            SetStatus(_host.Local("ui.recover.resetting", "Setting the new password..."));
            var reset = await _accounts.ResetPasswordAsync(user, request.ResetToken!, password);
            if (!reset.Succeeded)
            {
                SetStatus(_host.Friendly(reset.Error!));
                return;
            }

            Stage = LoginStage.Login;
            _host.Navigate(LoginStage.Login);
            SetStatus(
                _host.Format(
                    "ui.recover.done_code",
                    "Password reset. New recovery code (shown once): {0}. Log in.",
                    request.NewRecoveryCode!
                )
            );
        });
    }

    /// <summary>Changes the password of the signed-in account and returns to login.</summary>
    /// <param name="current">The current password.</param>
    /// <param name="password">The new password.</param>
    /// <param name="again">The new password typed a second time.</param>
    public void ChangePassword(string current, string password, string again)
    {
        if (current.Length == 0)
        {
            SetStatus(_host.Local("ui.account.need_current", "Type your current password."));
            return;
        }

        if (password.Length < 8)
        {
            SetStatus(_host.Local("ui.account.password", "The new password needs 8 or more characters."));
            return;
        }

        if (password != again)
        {
            SetStatus(_host.Local("ui.account.password_mismatch", "The two passwords are not the same."));
            return;
        }

        _host.Run(async () =>
        {
            SetStatus(_host.Local("ui.account.changing", "Changing the password..."));
            var result = await _accounts.ChangePasswordAsync(current, password);
            if (!result.Succeeded)
            {
                SetStatus(_host.Friendly(result.Error!));
                return;
            }

            Open(LoginStage.Login);
            SetStatus(_host.Local("ui.account.changed", "Password changed. Log in with the new password."));
        });
    }

    /// <summary>Deletes the signed-in account after a second press confirms.</summary>
    /// <param name="password">The password of the account.</param>
    public void DeleteAccount(string password)
    {
        if (password.Length == 0)
        {
            SetStatus(_host.Local("ui.account.need_delete_password", "Type your password first."));
            return;
        }

        if (!_confirmAccountDelete)
        {
            _confirmAccountDelete = true;
            SetStatus(
                _host.Local(
                    "ui.account.confirm_delete",
                    "Press Delete account again to remove the account and its data for good."
                )
            );
            return;
        }

        _confirmAccountDelete = false;
        _host.Run(async () =>
        {
            SetStatus(_host.Local("ui.account.deleting", "Deleting the account..."));
            var result = await _accounts.DeleteAccountAsync(password);
            if (!result.Succeeded)
            {
                SetStatus(_host.Friendly(result.Error!));
                return;
            }

            Open(LoginStage.Login);
            SetStatus(_host.Local("ui.account.deleted", "The account was deleted."));
        });
    }

    /// <summary>Creates a character and enters the world with it.</summary>
    /// <param name="name">The name typed.</param>
    /// <param name="classId">The chosen class, or empty for the default.</param>
    /// <param name="lookId">The chosen look, or empty for the class's first.</param>
    /// <param name="clearName">Empties the name box once the name has been used.</param>
    public void CreateCharacter(string name, Guid classId, Guid lookId, Action clearName)
    {
        name = name.Trim();
        if (name.Length < 3)
        {
            SetStatus(
                _host.Local("ui.characters.name_too_short", "A character name needs 3 or more letters or digits.")
            );
            return;
        }

        _host.Run(async () =>
        {
            var result = await _characterActions.CreateCharacterAsync(name, classId, lookId);
            if (!result.Succeeded)
            {
                SetStatus(result.Error!);
                return;
            }

            clearName();
            await RefreshCharactersAsync();
            Selected = Math.Max(0, _characters.FindIndex(c => c.Name == name));
            if (_characters.ElementAtOrDefault(Selected) is { } created)
            {
                await EnterWorldAsync(created);
            }

            // The character exists, so a failed entry is retried from the list, which has Play.
            if (Stage != LoginStage.Hud)
            {
                Stage = LoginStage.Characters;
                _host.Navigate(Stage);
            }
        });
    }

    /// <summary>Deletes the selected character after a second press confirms.</summary>
    public void DeleteCharacter()
    {
        if (_characters.ElementAtOrDefault(Selected) is not { } chosen)
        {
            SetStatus(_host.Local("ui.characters.none_to_delete", "There is no character to delete."));
            return;
        }

        if (_confirmDelete != chosen.Id)
        {
            _confirmDelete = chosen.Id;
            SetStatus(
                _host.Format("ui.characters.confirm_delete", "Press Delete again to delete {0} for good.", chosen.Name)
            );
            return;
        }

        _host.Run(async () =>
        {
            var result = await _characterActions.DeleteCharacterAsync(chosen.Id);
            _confirmDelete = null;
            SetStatus(
                result.Succeeded
                    ? _host.Format("ui.characters.deleted", "{0} was deleted.", chosen.Name)
                    : result.Error!
            );
            await RefreshCharactersAsync();
        });
    }

    /// <summary>Enters the world with a named character, or the selected one.</summary>
    /// <param name="name">The character name, or <see langword="null"/> for the selected one.</param>
    public void Play(string? name = null)
    {
        var chosen = name is null
            ? _characters.ElementAtOrDefault(Selected)
            : _characters.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (chosen is null)
        {
            SetStatus(_host.Local("ui.login.choose_character", "Choose a character first."));
            return;
        }

        _host.Run(() => EnterWorldAsync(chosen));
    }

    /// <summary>Leaves the world screen for login when the server closed the session.</summary>
    public void LeaveIfDisconnected()
    {
        if (Stage != LoginStage.Hud || _host.IsSessionActive)
        {
            return;
        }

        _host.Run(async () =>
        {
            var failed = _host.ServerFailed;
            await _host.DisconnectAsync();
            _host.NewGame();
            Open(LoginStage.Login);
            SetStatus(
                failed
                    ? _host.Local(
                        "ui.connection.server_error",
                        "Something went wrong on the server and it disconnected you. Log in again."
                    )
                    : _host.Local("ui.connection.lost", "You were disconnected from the server. Log in again.")
            );
        });
    }

    private string? CheckNewAccountText(string user, string password, string again)
    {
        return NewAccountProblemFor(user, password, again) switch
        {
            NewAccountProblem.UserName => _host.Local(
                "ui.register.user_name",
                "The user name needs 3 or more letters, digits or underscores."
            ),
            NewAccountProblem.Password => _host.Local(
                "ui.register.password",
                "The password needs 8 or more characters."
            ),
            NewAccountProblem.Mismatch => _host.Local(
                "ui.register.password_mismatch",
                "The two passwords are not the same."
            ),
            _ => null,
        };
    }

    private static NewAccountProblem NewAccountProblemFor(string user, string password, string again) =>
        user.Length < 3 || !user.All(c => char.IsLetterOrDigit(c) || c == '_') ? NewAccountProblem.UserName
        : password.Length < 8 ? NewAccountProblem.Password
        : password != again ? NewAccountProblem.Mismatch
        : NewAccountProblem.None;

    private async Task SignInAsync(string user, string password)
    {
        _host.NewGame();
        SetStatus(_host.Local("ui.login.signing_in", "Signing in..."));
        var result = await _accounts.LoginAsync(user, password);
        if (!result.Succeeded)
        {
            SetStatus(_host.Friendly(result.Error!));
            return;
        }

        await RefreshCharactersAsync();
        SetStatus(
            _characters.Count == 0
                ? _host.Local("ui.login.no_characters", "Create your first character.")
                : string.Empty
        );
        Stage = _characters.Count == 0 ? LoginStage.CreateCharacter : LoginStage.Characters;
        _host.Navigate(Stage);
    }

    private async Task EnterWorldAsync(AccountCharacter chosen)
    {
        // Before asking: what the server tells on entry belongs to the new game.
        _host.NewGame();
        SetStatus(_host.Local("ui.login.entering_world", "Entering the world..."));
        var result = _characterActions.PendingStaffLogin is not null
            ? await _characterActions.ConfirmStaffLoginAsync()
            : await _characterActions.SelectCharacterAsync(chosen.Id);
        if (!result.Succeeded)
        {
            SetStatus(
                _characterActions.PendingStaffLogin is { } pending
                    ? _host.Format(
                        "ui.login.staff_confirm",
                        "Press Play again to confirm staff login as {0}.",
                        pending.RoleName
                    )
                    : result.Error!
            );
            return;
        }

        SetStatus(string.Empty);
        Stage = LoginStage.Hud;
        _host.Navigate(LoginStage.Hud);
    }

    private async Task RefreshCharactersAsync()
    {
        var list = await _characterActions.ListCharactersAsync();
        _characters.Clear();
        _characters.AddRange(list.Characters);
        Selected = Math.Clamp(Selected, 0, Math.Max(0, _characters.Count - 1));
        _host.Changed();
    }

    private void SetStatus(string value)
    {
        if (string.Equals(Status, value, StringComparison.Ordinal))
        {
            return;
        }

        Status = value;
        _host.Changed();
    }

    private enum NewAccountProblem : byte
    {
        None,
        UserName,
        Password,
        Mismatch,
    }
}
