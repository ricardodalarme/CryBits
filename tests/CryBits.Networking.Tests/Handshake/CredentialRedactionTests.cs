using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>
/// Guards the rule that no description of a credential message echoes a password.
/// </summary>
public sealed class CredentialRedactionTests
{
    private const string Password = "correct-horse-battery-staple-DO-NOT-LOG";
    private static readonly Guid Nonce = new("99999999-8888-7777-6666-555555555555");

    [Fact]
    public void GeneratedAuthenticate_DoesNotFormatItsFields()
    {
        var authenticate = new Authenticate("player-one", Password, Nonce);

        string text = authenticate.ToString() ?? string.Empty;

        Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
        Assert.DoesNotContain("player-one", text, StringComparison.Ordinal);
    }
}
