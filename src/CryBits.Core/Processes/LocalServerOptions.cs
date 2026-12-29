namespace CryBits.Core.Processes;

/// <summary>How to start the server program on this computer.</summary>
public sealed record LocalServerOptions
{
    /// <summary>The server program assembly or executable to run.</summary>
    public required string Program { get; init; }

    /// <summary>The game folder the server runs.</summary>
    public required string GameFolder { get; init; }

    /// <summary>The connection string passed as <c>--database</c>.</summary>
    public required string Database { get; init; }

    /// <summary>The UDP game port, or <see langword="null"/> to pick a free one.</summary>
    public int? Port { get; init; }

    /// <summary>The TCP login port, or <see langword="null"/> to pick a free one.</summary>
    public int? LoginPort { get; init; }

    /// <summary>The <c>dotnet</c> program used when the server is run from a build.</summary>
    public string Dotnet { get; init; } = "dotnet";

    /// <summary>Whether closing standard input asks the server to stop.</summary>
    public bool ExitOnEof { get; init; }

    /// <summary>Whether the development tick controls are enabled.</summary>
    public bool Development { get; init; }

    /// <summary>The world seed, or <see langword="null"/> for the server's default.</summary>
    public ulong? Seed { get; init; }

    /// <summary>The file a development server records its inputs to, or <see langword="null"/> for none.</summary>
    public string? RecordPath { get; init; }

    /// <summary>The folder a per-run login certificate is written to, or <see langword="null"/> for the default.</summary>
    public string? LoginTlsDirectory { get; init; }

    /// <summary>Whether the server is ready only after it also printed its login certificate fingerprint.</summary>
    public bool RequireFingerprint { get; init; }

    /// <summary>How long the server has to report that it started.</summary>
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(60);
}
