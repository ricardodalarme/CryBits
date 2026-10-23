using System.Reflection;

namespace CryBits.Persistence.Tests;

public sealed class ProjectReferenceSmokeTests
{
    [Fact]
    public void PersistenceAssembly_Loads()
    {
        var assembly = Assembly.Load("CryBits.Persistence");
        Assert.Equal("CryBits.Persistence", assembly.GetName().Name);
    }
}
