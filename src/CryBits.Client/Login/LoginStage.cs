namespace CryBits.Client.Login;

/// <summary>The screen the login flow is showing, without naming the interface's screen type.</summary>
public enum LoginStage
{
    /// <summary>Signing in.</summary>
    Login,

    /// <summary>Creating an account.</summary>
    Register,

    /// <summary>Recovering an account by code.</summary>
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
