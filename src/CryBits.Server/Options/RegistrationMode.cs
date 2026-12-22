namespace CryBits.Server.Options;

/// <summary>Who may create a new account on a server.</summary>
public enum RegistrationMode : byte
{
    /// <summary>Anyone may sign up.</summary>
    Open = 0,

    /// <summary>Only players who know a configured invite code may sign up.</summary>
    InviteOnly = 1,

    /// <summary>No new accounts are accepted.</summary>
    Closed = 2,
}
