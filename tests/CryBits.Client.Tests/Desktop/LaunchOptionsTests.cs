using CryBits.Client.Desktop;

namespace CryBits.Client.Tests.Desktop;

public sealed class LaunchOptionsTests
{
    [Fact]
    public void Single_player_is_a_flag_and_keeps_the_other_options()
    {
        var options = LaunchOptions.Parse([
            "--game",
            "artifacts/game",
            "--single-player",
            "--database",
            "saves/hero.db",
            "--server-program",
            "artifacts/bin/CryBits.Server.App/debug/CryBits.Server.App.dll",
            "--volume",
            "0",
        ]);

        Assert.True(options.SinglePlayer);
        Assert.Equal("artifacts/game", options.Game);
        Assert.Equal("saves/hero.db", options.Database);
        Assert.EndsWith("CryBits.Server.App.dll", options.ServerProgram, StringComparison.Ordinal);
        Assert.Equal(0f, options.Play.Volume);
    }

    [Fact]
    public void A_remote_server_is_given_with_its_pin_and_login_port()
    {
        var options = LaunchOptions.Parse([
            "--server",
            "game.example.org:9000",
            "--login-port",
            "9001",
            "--pin",
            "ab12",
            "--trust-ca",
        ]);

        Assert.Equal("game.example.org", options.Host);
        Assert.Equal(9001, options.LoginPort);
        Assert.Equal("ab12", options.Pin);
        Assert.True(options.CertificateAuthority);
    }

    [Fact]
    public void An_unknown_option_still_fails_with_the_usage()
    {
        var error = Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(["--nope", "1"]));

        Assert.Contains("Unknown option", error.Message, StringComparison.Ordinal);
        Assert.Contains("--single-player", error.Message, StringComparison.Ordinal);
    }
}
