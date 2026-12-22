using System.Reflection;

namespace CryBits.CodeGen.Tests;

/// <summary>Confirms the code-generation test host resolves the target assemblies.</summary>
public sealed class ProjectReferenceSmokeTests
{
    [Theory]
    [InlineData("CryBits.CodeGen")]
    [InlineData("CryBits.Networking")]
    [InlineData("CryBits.Protocol.Schema")]
    public void TargetAssemblies_Load(string name)
    {
        var assembly = Assembly.Load(name);
        Assert.Equal(name, assembly.GetName().Name);
    }
}
