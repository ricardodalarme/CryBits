using CryBits.Server.Admin;
using CryBits.Server.Content;
using CryBits.Server.Tests.Setup;

namespace CryBits.Server.Tests.Admin;

/// <summary>Verifies the administrative content reload source maps valid, broken and missing bundles.</summary>
public sealed class AdminContentReloadTests
{
    [Fact]
    public async Task Reload_source_loads_a_compiled_bundle()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = CompiledContentFixture.Create();
        var (bytes, _) = fixture.Compile();
        var folder = Directory.CreateTempSubdirectory("crybits-reload-");
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, GameContent.BundleName), bytes);
            var source = new GameContentReloadSource(folder.FullName);

            var loaded = await source.LoadAsync(ct);

            Assert.True(loaded.IsSuccess, loaded.IsFailure ? loaded.Error.Message : null);
            Assert.Equal(CompiledContentFixture.Revision, loaded.Value.Revision);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Reload_source_reports_unavailable_without_a_game_folder()
    {
        var source = new GameContentReloadSource("   ");

        var loaded = await source.LoadAsync(TestContext.Current.CancellationToken);

        Assert.True(loaded.IsFailure);
        Assert.Equal(AdminErrors.ReloadUnavailable, loaded.Error.Code);
    }

    [Fact]
    public async Task Reload_source_maps_a_broken_bundle_to_reload_failed()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("crybits-reload-broken-");
        try
        {
            var path = Path.Combine(folder.FullName, GameContent.BundleName);
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            var source = new GameContentReloadSource(folder.FullName);

            var loaded = await source.LoadAsync(ct);

            Assert.True(loaded.IsFailure);
            Assert.Equal(AdminErrors.ReloadFailed, loaded.Error.Code);
            Assert.Contains(GameContent.BundleName, loaded.Error.Message, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Reload_source_maps_a_truncated_bundle_to_reload_failed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = CompiledContentFixture.Create();
        var (bytes, _) = fixture.Compile();
        var folder = Directory.CreateTempSubdirectory("crybits-reload-invalid-");
        try
        {
            File.WriteAllBytes(
                Path.Combine(folder.FullName, GameContent.BundleName),
                bytes[..Math.Max(1, bytes.Length / 2)]
            );
            var source = new GameContentReloadSource(folder.FullName);

            var loaded = await source.LoadAsync(ct);

            Assert.True(loaded.IsFailure);
            Assert.Equal(AdminErrors.ReloadFailed, loaded.Error.Code);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
