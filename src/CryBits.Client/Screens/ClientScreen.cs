namespace CryBits.Client.Screens;

/// <summary>
/// Where the player is. Each value is also the name of the screen file that shows it.
/// </summary>
public enum ClientScreen
{
    /// <summary>Signing in.</summary>
    Login,

    /// <summary>Creating an account.</summary>
    Register,

    /// <summary>Recovering an account.</summary>
    Recover,

    /// <summary>The settings of the signed-in account.</summary>
    Account,

    /// <summary>Choosing a character.</summary>
    Characters,

    /// <summary>Creating a character.</summary>
    CreateCharacter,

    /// <summary>In the world.</summary>
    Hud,
}
