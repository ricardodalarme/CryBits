using System.Reflection;

namespace CryBits.Protocol.Tests;

/// <summary>Confirms the protocol test host resolves the target assemblies.</summary>
public sealed class ProjectReferenceSmokeTests
{
    [Theory]
    [InlineData("CryBits.Protocol")]
    [InlineData("CryBits.Protocol.Schema")]
    public void TargetAssemblies_Load(string name)
    {
        var assembly = Assembly.Load(name);
        Assert.Equal(name, assembly.GetName().Name);
    }
}
