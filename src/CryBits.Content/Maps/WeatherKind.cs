namespace CryBits.Content.Maps;

/// <summary>The weather effect applied by a map environment.</summary>
public enum WeatherKind
{
    /// <summary>No weather effect.</summary>
    None = 0,

    /// <summary>Rain.</summary>
    Rain = 1,

    /// <summary>Snow.</summary>
    Snow = 2,

    /// <summary>Fog.</summary>
    Fog = 3,

    /// <summary>A storm, including rain and lightning.</summary>
    Storm = 4,
}
