using CryBits.Server.Characters;
using CryBits.Server.Composition;
using CryBits.Server.Sessions;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Server.Tests.Composition;

/// <summary>Verifies the composed server graph binds the handshake and spawn seams.</summary>
public sealed class HandshakeCompositionTests
{
    [Fact]
    public async Task Composition_resolves_the_handshake_factory_and_character_spawner()
    {
        await using var provider = ServerCompositionTests.BuildProvider();

        Assert.IsType<ServerSessionActorFactory>(provider.GetRequiredService<ISessionActorFactory>());
        Assert.IsType<CharacterSpawner>(provider.GetRequiredService<ICharacterSpawner>());
    }
}
