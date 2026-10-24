using CryBits.Content.Client;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Store;

namespace CryBits.Content.Service.Tests;

/// <summary>Locks the dependency boundaries of the content store, client, and host.</summary>
/// <remarks>
/// The store must stay free of transport and database types; the client must not reference the server,
/// the game protocol, simulation, or persistence. These assertions read the assembly reference table,
/// which is the same boundary the build enforces.
/// </remarks>
public sealed class ArchitectureBoundaryTests
{
    [Fact]
    public void Store_has_no_grpc_ef_or_service_reference()
    {
        var references = ReferencedNames(typeof(FileSystemContentStore).Assembly);

        Assert.DoesNotContain(references, name => name.StartsWith("Grpc", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.Contains("EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Content.Service", StringComparison.Ordinal));
        Assert.Contains("CryBits.Content", references);
        Assert.Contains("CryBits.Content.Format", references);
        Assert.Contains("CryBits.Core", references);
    }

    [Fact]
    public void Client_does_not_reference_server_game_or_persistence_assemblies()
    {
        var references = ReferencedNames(typeof(ContentServiceClient).Assembly);

        Assert.DoesNotContain("CryBits.Content.Service", references);
        Assert.Contains("CryBits.Content.Service.Contracts", references);
        Assert.DoesNotContain("CryBits.Content.Store", references);
        Assert.DoesNotContain("CryBits.Protocol", references);
        Assert.DoesNotContain("CryBits.Simulation", references);
        Assert.DoesNotContain("CryBits.Simulation.Contracts", references);
        Assert.DoesNotContain("CryBits.Persistence", references);
        Assert.DoesNotContain("CryBits.Net", references);
        Assert.Contains(references, name => name.StartsWith("Grpc", StringComparison.Ordinal));
    }

    [Fact]
    public void Config_constants_are_stable()
    {
        Assert.Equal("not_found", ContentServiceErrorCodes.NotFound);
        Assert.Equal("conflict", ContentServiceErrorCodes.Conflict);
        Assert.Equal("validation_failed", ContentServiceErrorCodes.ValidationFailed);
        Assert.Equal("unauthorized", ContentServiceErrorCodes.Unauthorized);
        Assert.Equal("hash_mismatch", ContentServiceErrorCodes.HashMismatch);
        Assert.Equal("unavailable", ContentServiceErrorCodes.Unavailable);

        Assert.Equal("ContentEditor", ContentRoles.Editor);
        Assert.Equal("ContentPublisher", ContentRoles.Publisher);
        Assert.Equal("ContentAdmin", ContentRoles.Admin);
        Assert.Equal("authorization", ContentAuthMetadata.AuthorizationKey);
        Assert.Equal("Bearer token", ContentAuthMetadata.Bearer("token"));
    }

    private static HashSet<string> ReferencedNames(System.Reflection.Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
}
