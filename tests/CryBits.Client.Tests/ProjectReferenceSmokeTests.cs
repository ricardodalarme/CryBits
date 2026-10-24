using System.Reflection;

namespace CryBits.Client.Tests;

/// <summary>Confirms the client test host resolves the client assemblies.</summary>
public sealed class ProjectReferenceSmokeTests
{
    [Theory]
    [InlineData("CryBits.Presentation")]
    [InlineData("CryBits.Client.Runtime")]
    [InlineData("CryBits.Audio")]
    [InlineData("CryBits.Input")]
    public void TargetAssemblies_Load(string name)
    {
        var assembly = Assembly.Load(name);
        Assert.Equal(name, assembly.GetName().Name);
    }
}
