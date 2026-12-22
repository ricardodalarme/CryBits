using CryBits.Content.Pipeline.Scripts;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Tests.Scripts;

/// <summary>
/// Approved-API policy tests: every blocked group, and every indirect way to reach it.
/// </summary>
public sealed class ScriptPolicyTests
{
    /// <summary>File APIs are blocked through direct calls, namespaces, aliases, and using static.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives placed after <c>using Api;</c>.</param>
    [Theory]
    [InlineData("System.IO.File.Delete(\"x\");", "")]
    [InlineData("File.Delete(\"x\");", "using System.IO;")]
    [InlineData("IO.File.Delete(\"x\");", "using IO = System.IO;")]
    [InlineData("Delete(\"x\");", "using static System.IO.File;")]
    [InlineData("var stream = new MemoryStream();", "using System.IO;")]
    [InlineData("var info = new System.IO.FileInfo(\"x\");", "")]
    [InlineData("global::System.IO.File.Delete(\"x\");", "")]
    [InlineData("FileType.Delete(\"x\");", "using FileType = System.IO.File;")]
    public void Files_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedFiles);

    /// <summary>Network APIs are blocked, including sockets and aliases.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("var client = new System.Net.Http.HttpClient();", "")]
    [InlineData("var host = System.Net.Dns.GetHostName();", "")]
    [InlineData("var host = Net.Dns.GetHostName();", "using Net = System.Net;")]
    [InlineData("var host = GetHostName();", "using static System.Net.Dns;")]
    [InlineData("var client = new System.Net.Sockets.TcpClient();", "")]
    [InlineData("var address = System.Net.IPAddress.Loopback;", "")]
    public void Network_is_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedNetwork);

    /// <summary>Process APIs are blocked, including ProcessStartInfo and aliases.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("System.Diagnostics.Process.Start(\"x\");", "")]
    [InlineData("var info = new System.Diagnostics.ProcessStartInfo(\"x\");", "")]
    [InlineData("var process = new Process();", "using System.Diagnostics;")]
    [InlineData("P.Process.Start(\"x\");", "using P = System.Diagnostics;")]
    [InlineData("Start(\"x\");", "using static System.Diagnostics.Process;")]
    public void Processes_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedProcesses);

    /// <summary>Reflection, Type, Activator, and native interop are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("var assembly = System.Reflection.Assembly.GetExecutingAssembly();", "")]
    [InlineData("var instance = System.Activator.CreateInstance(typeof(int));", "")]
    [InlineData("var methods = typeof(int).GetMethods();", "")]
    [InlineData("var assembly = GetExecutingAssembly();", "using static System.Reflection.Assembly;")]
    [InlineData("var pointer = System.Runtime.InteropServices.Marshal.AllocHGlobal(1);", "")]
    [InlineData("var handle = System.Runtime.InteropServices.GCHandle.Alloc(this);", "")]
    [InlineData("var assembly = System.Reflection.Assembly.GetExecutingAssembly();", "using System.Reflection;")]
    public void Reflection_is_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedReflection);

    /// <summary>A native-interop attribute is also caught on the resolved attribute symbol.</summary>
    [Fact]
    public void Native_interop_attribute_is_blocked()
    {
        var source = """
            using System.Runtime.InteropServices;

            public static class Native
            {
                [DllImport("kernel32.dll")]
                internal static extern int GetCurrentProcessId();
            }
            """;

        var diagnostic = AssertBlockedSource(source, ScriptDiagnosticCodes.BlockedReflection, "Native.cs");

        Assert.Equal("Native.cs", diagnostic.FilePath);
    }

    /// <summary>Threads, tasks, parallel work, and timers are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("System.Threading.Thread.Sleep(1);", "")]
    [InlineData("Sleep(1);", "using static System.Threading.Thread;")]
    [InlineData("System.Threading.Tasks.Task.Run(() => { });", "")]
    [InlineData("Run(() => { });", "using static System.Threading.Tasks.Task;")]
    [InlineData("System.Threading.Tasks.Parallel.For(0, 1, _ => { });", "")]
    [InlineData("var timer = new System.Threading.Timer(_ => { }, null, 0, 1);", "")]
    [InlineData("var timer = new System.Timers.Timer(10);", "")]
    public void Threads_tasks_and_timers_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedThreads);

    /// <summary>Wall-clock and timer APIs are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("var now = System.DateTime.UtcNow; e.Say(now.ToString());", "")]
    [InlineData("var now = DT.UtcNow; e.Say(now.ToString());", "using DT = System.DateTime;")]
    [InlineData("var now = UtcNow; e.Say(now.ToString());", "using static System.DateTime;")]
    [InlineData("var now = System.DateTimeOffset.Now; e.Say(now.ToString());", "")]
    [InlineData("var watch = System.Diagnostics.Stopwatch.StartNew(); e.Say(watch.ToString());", "")]
    [InlineData("var ticks = System.Environment.TickCount; e.Say(ticks.ToString());", "")]
    [InlineData("var ticks = System.Environment.TickCount64; e.Say(ticks.ToString());", "")]
    [InlineData("var zone = System.TimeZoneInfo.Local; e.Say(zone.ToString());", "")]
    [InlineData("var ticks = TickCount; e.Say(ticks.ToString());", "using static System.Environment;")]
    public void Time_is_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedTime);

    /// <summary>System.Random is blocked through constructors, static members, aliases, and static imports.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("var random = new System.Random(); e.Say(random.ToString());", "")]
    [InlineData("var random = new R(); e.Say(random.ToString());", "using R = System.Random;")]
    [InlineData("var random = new Random(); e.Say(random.ToString());", "using System;")]
    [InlineData("var random = Shared; e.Say(random.ToString());", "using static System.Random;")]
    [InlineData("var random = System.Random.Shared; e.Say(random.ToString());", "")]
    public void Random_is_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedRandom);

    /// <summary>Floating-point and decimal types, literals, and APIs returning them are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("double value = 1; e.Say(value.ToString());", "")]
    [InlineData("double value = 1.5; e.Say(value.ToString());", "")]
    [InlineData("float value = 1f; e.Say(value.ToString());", "")]
    [InlineData("var value = 1.5; e.Say(value.ToString());", "")]
    [InlineData("decimal value = 1.5m; e.Say(value.ToString());", "")]
    [InlineData("decimal value = 1; e.Say(value.ToString());", "")]
    [InlineData("var value = System.Math.Sin(1); e.Say(value.ToString());", "")]
    [InlineData("var value = (double)1; e.Say(value.ToString());", "")]
    [InlineData("var value = 1f + 1; e.Say(value.ToString());", "")]
    [InlineData("D value = 1; e.Say(value.ToString());", "using D = System.Double;")]
    [InlineData("var value = NaN; e.Say(value.ToString());", "using static System.Double;")]
    public void Floating_point_and_decimal_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedFloatingPoint);

    /// <summary>Using an approved API, integer math, and an unused banned import still compiles.</summary>
    [Fact]
    public void Allowed_script_still_compiles()
    {
        var source = """
            using Api;
            using System;
            using System.IO;

            public static class Allowed
            {
                public static void Open(EventContext e)
                {
                    var absolute = Math.Abs(-7);
                    e.Say(e.Level.ToString());
                    e.Say(absolute.ToString());
                }
            }
            """;

        var result = ScriptTestApi.SharedCompiler.Compile(
            ScriptRequests.One(source, ScriptTestApi.Reference));

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static ScriptDiagnostic AssertBlocked(
        string body,
        string usings,
        string expectedCode,
        string path = "MagicChest.cs")
    {
        var source = $$"""
            using Api;
            {{usings}}

            public static class Script
            {
                public static void Execute(EventContext e)
                {
                    {{body}}
                }
            }
            """;

        return AssertBlockedSource(source, expectedCode, path);
    }

    private static ScriptDiagnostic AssertBlockedSource(string source, string expectedCode, string path = "MagicChest.cs")
    {
        var result = ScriptTestApi.SharedCompiler.Compile(
            ScriptRequests.One(source, ScriptTestApi.Reference, path));

        Assert.False(result.Success, ScriptTestApi.Describe(result));
        Assert.Empty(result.AssemblyBytes);
        var matches = result.Diagnostics.Where(item =>
            item.Severity == DiagnosticSeverity.Error
            && string.Equals(item.Code, expectedCode, StringComparison.Ordinal)).ToArray();
        Assert.True(matches.Length > 0, ScriptTestApi.Describe(result));
        var diagnostic = matches[0];
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.True(diagnostic.Line > 0, "The diagnostic names a line.");
        Assert.True(diagnostic.Column > 0, "The diagnostic names a column.");
        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Suggestion), "The diagnostic names a suggestion.");
        return diagnostic;
    }
}
