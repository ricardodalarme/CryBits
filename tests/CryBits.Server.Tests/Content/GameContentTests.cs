using CryBits.Server.Content;
using CryBits.Server.Tests.Setup;

namespace CryBits.Server.Tests.Content;

public sealed class GameContentTests
{
    [Fact]
    public void A_built_game_folder_loads()
    {
        using var fixture = CompiledContentFixture.Create();
        var (bytes, _) = fixture.Compile();
        var folder = Directory.CreateTempSubdirectory("crybits-game-");
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, GameContent.BundleName), bytes);

            var snapshot = GameContent.Load(folder.FullName);

            Assert.Equal(CompiledContentFixture.Revision, snapshot.Revision);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_broken_bundle_stops_startup_and_names_the_file()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-game-");
        try
        {
            var file = Path.Combine(folder.FullName, GameContent.BundleName);
            File.WriteAllBytes(file, [1, 2, 3]);

            var error = Assert.Throws<InvalidOperationException>(() => GameContent.Load(folder.FullName));

            Assert.Contains(GameContent.BundleName, error.Message, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
