using System.Text.RegularExpressions;

namespace CryBits.Net.Tests;

/// <summary>
/// Guards the transport sources against any dependency on a real clock or an unseeded random source.
/// </summary>
public sealed partial class DeterminismGuardTests
{
    private static readonly string[] ForbiddenTokens =
    [
        "System.Random",
        "new Random(",
        "DateTime.Now",
        "DateTime.UtcNow",
        "DateTimeOffset",
        "Guid.NewGuid",
        "Stopwatch",
        "Environment.TickCount",
        "Task.Delay",
        "Thread.Sleep",
    ];

    [Fact]
    public void NetSources_UseNeitherWallClockNorUnseededRandomness()
    {
        var root = FindRepositoryRoot();
        var directory = Path.Combine(root, "src", "CryBits.Net");
        var failures = new List<string>();

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);

            foreach (var token in ForbiddenTokens)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TransportSources_DoNotReferencePlatformSockets()
    {
        var root = FindRepositoryRoot();
        var directory = Path.Combine(root, "src", "CryBits.Net");
        var socketPattern = SocketTypes();
        var failures = new List<string>();

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);

            // Quic/ is the one place allowed to touch the platform socket stack. Every entry point
            // probes QuicListener.IsSupported/QuicConnection.IsSupported before calling MsQuic.
            var isQuicImplementation =
                file.Contains($"{Path.DirectorySeparatorChar}Quic{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

            if (!isQuicImplementation && socketPattern.IsMatch(text))
            {
                failures.Add($"{Path.GetRelativePath(root, file)}: uses a platform socket type.");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [GeneratedRegex(@"\b(Socket|UdpClient|TcpClient|TcpListener|NetworkStream|QuicConnection)\b")]
    private static partial Regex SocketTypes();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root (CryBits.slnx).");
    }
}
