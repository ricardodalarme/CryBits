using System.Reflection;

namespace CryBits.Net.Tests;

public sealed class ProjectReferenceSmokeTests
{
    [Fact]
    public void NetAssembly_Loads()
    {
        var assembly = Assembly.Load("CryBits.Net");
        Assert.Equal("CryBits.Net", assembly.GetName().Name);
    }
}
