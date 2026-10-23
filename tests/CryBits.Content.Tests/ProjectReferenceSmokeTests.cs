using System.Reflection;

namespace CryBits.Content.Tests;

/// <summary>Confirms the content test host resolves the target assembly.</summary>
public sealed class ProjectReferenceSmokeTests
{
    [Fact]
    public void ContentAssembly_Loads()
    {
        var assembly = Assembly.Load("CryBits.Content");
        Assert.Equal("CryBits.Content", assembly.GetName().Name);
    }
}
