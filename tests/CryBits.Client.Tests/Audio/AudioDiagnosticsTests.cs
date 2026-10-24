using CryBits.Audio;
using CryBits.Core.Diagnostics;

namespace CryBits.Client.Tests.Audio;

/// <summary>The diagnostic sink is safe to write from an activation worker.</summary>
public sealed class AudioDiagnosticsTests
{
    [Fact]
    public void CollectingSink_RecordsConcurrentReports()
    {
        var sink = new CollectingAudioDiagnostics();

        Parallel.For(
            0,
            2_000,
            i => sink.Report(new Diagnostic("audio.test", DiagnosticSeverity.Warning, "report", i.ToString())));

        Assert.Equal(2_000, sink.Count);
        Assert.Equal(2_000, sink.Items.Count);
    }

    [Fact]
    public void Items_IsASnapshotThatDoesNotChangeWhenTheSinkDoes()
    {
        var sink = new CollectingAudioDiagnostics();
        sink.Report(new Diagnostic("audio.test", DiagnosticSeverity.Warning, "first"));

        IReadOnlyList<Diagnostic> snapshot = sink.Items;
        sink.Report(new Diagnostic("audio.test", DiagnosticSeverity.Warning, "second"));

        Assert.Single(snapshot);
        Assert.Equal(2, sink.Count);
    }

    [Fact]
    public void Clear_ForgetsEverything()
    {
        var sink = new CollectingAudioDiagnostics();
        sink.Report(new Diagnostic("audio.test", DiagnosticSeverity.Warning, "first"));

        sink.Clear();

        Assert.Empty(sink.Items);
        Assert.Equal(0, sink.Count);
    }
}
