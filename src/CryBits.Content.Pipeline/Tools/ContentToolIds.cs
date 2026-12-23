namespace CryBits.Content.Pipeline.Tools;

/// <summary>Creates stable non-empty identities for content the tools author.</summary>
/// <remarks>
/// Tool calls do not use seeded or wall-clock randomness. When an agent omits an identity, the tool
/// derives one from stable text such as the definition kind and its name, so the same request in the
/// same project yields the same identity. An explicit identity always wins.
/// </remarks>
public static class ContentToolIds
{
    /// <summary>Derives a deterministic non-empty content identity from stable text.</summary>
    /// <param name="seed">The stable text to hash.</param>
    /// <returns>A deterministic UUID.</returns>
    /// <exception cref="ArgumentException"><paramref name="seed"/> is empty or whitespace.</exception>
    public static Guid Derive(string seed) => StableContentIds.Derive(seed);
}
