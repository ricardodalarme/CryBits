using System.Reflection;

namespace CryBits.Simulation.Tests;

/// <summary>Confirms the simulation test host resolves the target assemblies.</summary>
public sealed class ProjectReferenceSmokeTests
{
    [Theory]
    [InlineData("CryBits.Core")]
    [InlineData("CryBits.Content")]
    [InlineData("CryBits.Simulation.Contracts")]
    [InlineData("CryBits.Simulation.Movement")]
    [InlineData("CryBits.Simulation")]
    public void TargetAssemblies_Load(string name)
    {
        var assembly = Assembly.Load(name);
        Assert.Equal(name, assembly.GetName().Name);
    }
}
