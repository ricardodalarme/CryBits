using CryBits.Client.Startup;
using CryBits.Content.Pipeline;

namespace CryBits.Cli.Tests;

public sealed class PhoneAppPlanTests
{
    private static readonly ProjectSettings Phone = new()
    {
        Platforms = ["android"],
        App = new AppSettings("com.example.game", "Game"),
        Server = new ServerSettings("play.example.com", Pin: "ab"),
    };

    [Fact]
    public void A_game_without_a_list_is_not_built_for_a_phone()
    {
        var refused = Assert.Throws<InvalidDataException>(() =>
            PhoneAppPlan.Create(new ProjectSettings(), ProjectSettings.Android)
        );

        Assert.Contains("does not list 'android'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_listed_phone_is_built()
    {
        Assert.Equal(ProjectSettings.Android, PhoneAppPlan.Create(Phone, ProjectSettings.Android).Platform);
        Assert.Throws<InvalidDataException>(() => PhoneAppPlan.Create(Phone, ProjectSettings.Ios));
    }

    [Fact]
    public void The_app_connects_where_the_game_says()
    {
        var json = PhoneAppPlan.Create(Phone, ProjectSettings.Android).ConnectionJson();

        var connection = PackagedGame.ReadConnection(System.Text.Encoding.UTF8.GetBytes(json));

        Assert.Equal("play.example.com", connection.Host);
        Assert.Equal("ab", connection.Pin);
        Assert.Equal(7778, connection.LoginPort);
    }

    [Theory]
    [InlineData( /*lang=json,strict*/
        """{ "platforms": [] }""",
        "is empty"
    )]
    [InlineData( /*lang=json,strict*/
        """{ "platforms": ["phone"] }""",
        "unknown platform 'phone'"
    )]
    [InlineData( /*lang=json,strict*/
        """{ "androidApp": { "minimumVersion": 28 } }""",
        "below 29"
    )]
    [InlineData( /*lang=json,strict*/
        """{ "iosApp": { "minimumVersion": "14.0" } }""",
        "at least 15.0"
    )]
    [InlineData( /*lang=json,strict*/
        """{ "platform": ["ios"] }""",
        "platform"
    )]
    public void A_wrong_project_file_says_what_is_wrong(string json, string expected)
    {
        var folder = Directory.CreateTempSubdirectory("crybits-project-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, ProjectSettings.FileName), json);

            var refused = Assert.Throws<InvalidDataException>(() => ProjectSettings.Read(folder.FullName));

            Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
