namespace CryBits.Networking.Versioning;

/// <summary>Result of comparing two peers' protocol identity.</summary>
public enum CompatibilityResult : byte
{
    /// <summary>The peers can talk: same major version, same schema, all required capabilities.</summary>
    Compatible = 0,

    /// <summary>The protocol major versions differ. Fatal.</summary>
    MajorMismatch = 1,

    /// <summary>The peers were generated from different schemas. Fatal.</summary>
    SchemaMismatch = 2,

    /// <summary>The peer does not advertise a capability this side requires. Fatal for the session.</summary>
    MissingCapability = 3,
}
