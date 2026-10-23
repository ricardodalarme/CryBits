using CryBits.Core.Ids;

namespace CryBits.Core.Tests.Ids;

/// <summary>Shared assertions for the Guid-backed identifier contract.</summary>
internal static class GuidIdAssertions
{
    /// <summary>Asserts that a generated identity is a non-empty UUID version 7 value.</summary>
    /// <param name="value">The generated Guid.</param>
    public static void AssertVersion7(Guid value)
    {
        Assert.NotEqual(Guid.Empty, value);
        Assert.Equal(7, value.Version);
    }
}
