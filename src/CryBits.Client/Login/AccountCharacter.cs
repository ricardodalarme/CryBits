using System.Collections.Immutable;

namespace CryBits.Client.Login;

/// <summary>One character of the account.</summary>
/// <param name="Id">The stable character identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="Level">The level.</param>
/// <param name="ClassId">The class definition identity.</param>
/// <param name="LookId">The chosen look, or empty for the class sprite.</param>
/// <param name="Equipment">The worn items that change the look, indexed by equipment slot.</param>
public sealed record AccountCharacter(
    string Id,
    string Name,
    int Level,
    string ClassId,
    Guid LookId = default,
    ImmutableArray<Guid> Equipment = default
);
