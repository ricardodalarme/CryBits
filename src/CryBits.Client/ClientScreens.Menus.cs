using System.Globalization;
using CryBits.Client.Session;
using CryBits.Client.Interface;
using CryBits.Content.Definitions;

namespace CryBits.Client;

/// <summary>The sign-in, sign-up and character screens.</summary>
public sealed partial class ClientScreens
{
    private int _class;
    private string? _confirmDelete;

    /// <summary>What is wrong with a new account, or <see langword="null"/> when the server may be asked.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="again">The password typed a second time.</param>
    public static string? CheckNewAccount(string user, string password, string again)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);

        return user.Length < 3 || !user.All(c => char.IsLetterOrDigit(c) || c == '_')
            ? "The user name needs 3 or more letters, digits or underscores."
            : password.Length < 8 ? "The password needs 8 or more characters."
            : password != again ? "The two passwords are not the same."
            : null;
    }

    /// <summary>Does what Enter means on the screen on display.</summary>
    public void Submit()
    {
        var action = Screen switch
        {
            "Login" => "client.login",
            "Register" => "client.register",
            "Characters" => "client.create_character",
            _ => null,
        };
        if (action is not null)
        {
            Bindings.Actions[action]();
        }
    }

    // Transport and handshake failures read like logs; a player needs to know what to do.
    private static string Friendly(string error) =>
        error.Contains("unreachable", StringComparison.OrdinalIgnoreCase)
            ? "The server is not answering. Check that it is running, then try again."
            : error.Contains("credential", StringComparison.OrdinalIgnoreCase)
                || error.Contains("protocol error", StringComparison.OrdinalIgnoreCase)
                ? "Wrong user name or password."
                : error;

    private void BindMenus(InterfaceBindings b)
    {
        b.Values["client.status"] = () => Status;
        b.Actions["client.login"] = () =>
        {
            var (user, password) = Credentials();
            if (user.Length == 0 || password.Length == 0)
            {
                Status = "Type your user name and password.";
                return;
            }

            LogIn(user, password);
        };
        b.Actions["client.show_register"] = () => Open("Register");
        b.Actions["client.show_login"] = () => Open("Login");
        b.Actions["client.register"] = Register;
        b.Actions["client.create_character"] = CreateCharacter;
        b.Actions["client.delete_character"] = DeleteCharacter;
        b.Actions["client.play"] = () => Play();
        b.Actions["client.logout"] = () => Run(async () =>
        {
            await _session.DisconnectAsync();
            Open("Login");
        });
        b.Lists["client.characters"] = () => [.. _characters.Select((c, index) => new ListEntry(
            $"{(index == _character ? "> " : string.Empty)}{c.Name}  -  {ClassName(c.ClassId)}, level {c.Level}",
            () =>
            {
                _character = index;
                _confirmDelete = null;
            }))];
        b.Lists["client.classes"] = () => [.. Classes.Select((c, index) => new ListEntry(
            $"{(index == _class ? "> " : string.Empty)}{Text(c.Name)}",
            () => _class = index))];
        b.Values["client.class_info"] = () => SelectedClass is { } chosen
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{(chosen.Description is { } about ? Text(about) + "\n" : string.Empty)}Health {chosen.BaseVitals.MaxHp}   Mana {chosen.BaseVitals.MaxMp}")
            : string.Empty;
    }

    private IReadOnlyList<ClassDefinition> Classes => [.. Content.Definitions.Classes.All];

    private ClassDefinition? SelectedClass => Classes.ElementAtOrDefault(_class);

    private string ClassName(string id) =>
        Classes.FirstOrDefault(c => c.Id.Value.ToString("D") == id) is { } found
            ? Text(found.Name)
            : "Adventurer";

    private void Open(string screen)
    {
        Status = string.Empty;
        _confirmDelete = null;
        Screen = screen;
    }

    private void Register()
    {
        var (user, password) = Credentials();
        if (CheckNewAccount(user, password, ConfirmPassword()) is { } wrong)
        {
            Status = wrong;
            return;
        }

        var invite = InviteCode().Trim();
        Run(async () =>
        {
            Status = "Creating the account...";
            IClientSessionCommands commands = _session;
            ClientCommandResult result = await commands.RegisterAsync(
                user,
                password,
                invite.Length == 0 ? null : invite);
            if (!result.Succeeded)
            {
                Status = Friendly(result.Error!);
                return;
            }

            Screen = "Login";
            Status = string.IsNullOrEmpty(result.RecoveryCode)
                ? "Account created. Log in to play."
                : $"Account created. Recovery code (shown once): {result.RecoveryCode}. Log in to play.";
        });
    }

    private void CreateCharacter()
    {
        var name = NewCharacterName().Trim();
        if (name.Length < 3)
        {
            Status = "A character name needs 3 or more letters or digits.";
            return;
        }

        Run(async () =>
        {
            ClientCommandResult result = await _session.CreateCharacterAsync(name, SelectedClass?.Id.Value ?? Guid.Empty);
            Status = result.Succeeded ? $"{name} is ready. Press Play." : result.Error!;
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
            Status = "There is no character to delete.";
            return;
        }

        if (_confirmDelete != chosen.Id)
        {
            _confirmDelete = chosen.Id;
            Status = $"Press Delete again to delete {chosen.Name} for good.";
            return;
        }

        Run(async () =>
        {
            ClientCommandResult result = await _session.DeleteCharacterAsync(chosen.Id);
            _confirmDelete = null;
            Status = result.Succeeded ? $"{chosen.Name} was deleted." : result.Error!;
            await RefreshCharactersAsync();
        });
    }
}
