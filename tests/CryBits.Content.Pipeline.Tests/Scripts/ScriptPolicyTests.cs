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

    /// <summary>XML APIs are blocked; they can read files and open connections.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData(
        "var document = System.Xml.Linq.XDocument.Load(\"file:///tmp/x.xml\"); e.Say(document.ToString());",
        ""
    )]
    [InlineData(
        "var document = System.Xml.Linq.XDocument.Load(\"http://example.test/x.xml\"); e.Say(document.ToString());",
        ""
    )]
    [InlineData("var document = new System.Xml.XmlDocument(); document.Load(\"x.xml\");", "")]
    [InlineData("var reader = System.Xml.XmlReader.Create(\"x.xml\"); e.Say(reader.ToString());", "")]
    [InlineData("var document = XDocument.Load(\"x.xml\"); e.Say(document.ToString());", "using System.Xml.Linq;")]
    public void Xml_is_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedUnapprovedApi);

    /// <summary>Certificate and version-info file readers are blocked as file access.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData(
        "var certificate = new System.Security.Cryptography.X509Certificates.X509Certificate2(\"x.pfx\"); e.Say(certificate.ToString());",
        ""
    )]
    [InlineData(
        "var certificates = new System.Security.Cryptography.X509Certificates.X509Certificate2Collection(); certificates.Import(\"x.pfx\");",
        ""
    )]
    [InlineData("var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(\"x.dll\"); e.Say(info.ToString());", "")]
    public void File_reading_helpers_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedFiles);

    /// <summary>AppDomain assembly loading, Debugger, and expression trees are blocked as reflection.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("System.AppDomain.CurrentDomain.ExecuteAssembly(\"x.dll\");", "")]
    [InlineData("System.Diagnostics.Debugger.Launch();", "")]
    [InlineData(
        "var expression = System.Linq.Expressions.Expression.Call(typeof(int).GetMethod(\"ToString\")); e.Say(expression.ToString());",
        ""
    )]
    [InlineData("System.Delegate d = new System.Action(() => { }); d.DynamicInvoke();", "")]
    public void Indirect_reflection_is_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedReflection);

    /// <summary>Every System.Environment member is blocked; time and process members keep their codes.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    /// <param name="expectedCode">The diagnostic code expected.</param>
    [Theory]
    [InlineData("System.Environment.Exit(0);", "", ScriptDiagnosticCodes.BlockedProcesses)]
    [InlineData("System.Environment.FailFast(\"stop\");", "", ScriptDiagnosticCodes.BlockedProcesses)]
    [InlineData("Exit(0);", "using static System.Environment;", ScriptDiagnosticCodes.BlockedProcesses)]
    [InlineData(
        "var value = System.Environment.NewLine; e.Say(value);",
        "",
        ScriptDiagnosticCodes.BlockedUnapprovedApi
    )]
    [InlineData(
        "var value = System.Environment.UserName; e.Say(value);",
        "",
        ScriptDiagnosticCodes.BlockedUnapprovedApi
    )]
    public void Environment_is_blocked(string body, string usings, string expectedCode) =>
        AssertBlocked(body, usings, expectedCode);

    /// <summary>Dynamic binding is rejected even when the Microsoft.CSharp reference is supplied.</summary>
    [Fact]
    public void Dynamic_is_blocked_with_the_csharp_binder_available()
    {
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var csharpPath = Path.Combine(runtimeDirectory, "Microsoft.CSharp.dll");
        Assert.True(File.Exists(csharpPath), "Microsoft.CSharp.dll is part of the runtime.");
        var binderReference = ScriptReferenceAssembly.FromFile(csharpPath);
        var source = """
            using Api;

            public static class Script
            {
                public static void Execute(EventContext e)
                {
                    dynamic value = 1;
                    e.Say(value.ToString());
                }
            }
            """;
        var result = ScriptTestApi.SharedCompiler.Compile(
            new ScriptCompilationRequest([new ScriptSource("Dynamic.cs", source)])
            {
                References = [ScriptTestApi.Reference, binderReference],
            }
        );

        Assert.False(result.Success, ScriptTestApi.Describe(result));
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == ScriptDiagnosticCodes.BlockedDynamic && diagnostic.Severity == DiagnosticSeverity.Error
        );
    }

    /// <summary>Floating-point wrapper types and numeric helpers are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData(
        "var value = System.Numerics.Complex.Sin(new System.Numerics.Complex(1, 2)); e.Say(value.ToString());",
        ""
    )]
    [InlineData("var value = System.MathF.ILogB(1); e.Say(value.ToString());", "")]
    [InlineData("var value = System.BitConverter.DoubleToInt64Bits(1); e.Say(value.ToString());", "")]
    [InlineData("var value = System.BitConverter.GetBytes(1.5); e.Say(value.ToString());", "")]
    [InlineData("var value = System.Numerics.Vector3.One; e.Say(value.ToString());", "")]
    public void Numeric_wrapper_types_and_helpers_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedFloatingPoint);

    /// <summary>Implicit conversions to floating point are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("int source = 1; double value = source; e.Say(value.ToString());", "")]
    [InlineData("bool flag = true; var value = flag ? 1 : 2.0; e.Say(value.ToString());", "")]
    [InlineData("var values = new System.Collections.Generic.List<double>(); e.Say(values.ToString());", "")]
    [InlineData("long value = (long)1.5; e.Say(value.ToString());", "")]
    [InlineData("var value = (double)1; e.Say(value.ToString());", "")]
    public void Implicit_floating_point_conversions_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedFloatingPoint);

    /// <summary>Nondeterministic Guid, cryptographic RNG, and HashCode APIs are blocked.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("var id = System.Guid.NewGuid(); e.Say(id.ToString());", "")]
    [InlineData(
        "var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(4); e.Say(bytes.ToString());",
        ""
    )]
    [InlineData("var hash = System.HashCode.Combine(1, 2); e.Say(hash.ToString());", "")]
    public void Nondeterministic_apis_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedRandom);

    /// <summary>APIs outside the approved subset are blocked by default.</summary>
    /// <param name="body">The statement placed inside the script method.</param>
    /// <param name="usings">Extra using directives.</param>
    [Theory]
    [InlineData("System.Console.WriteLine(\"x\");", "")]
    [InlineData("System.GC.Collect();", "")]
    [InlineData("System.Diagnostics.Debug.WriteLine(\"x\");", "")]
    [InlineData("var culture = System.Globalization.CultureInfo.CurrentCulture; e.Say(culture.ToString());", "")]
    public void Unapproved_apis_are_blocked(string body, string usings) =>
        AssertBlocked(body, usings, ScriptDiagnosticCodes.BlockedUnapprovedApi);

    /// <summary>Integer math, collections, LINQ, text, and BigInteger still compile.</summary>
    [Fact]
    public void Deterministic_approved_apis_compile()
    {
        var source = """
            using Api;
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Numerics;
            using System.Text;

            public static class Approved
            {
                public static void Execute(EventContext e)
                {
                    var numbers = new List<int> { 3, 1, 2 };
                    var total = numbers.Where(value => value > 0).OrderBy(value => value).Sum();
                    var text = new StringBuilder();
                    text.Append(Math.Abs(-7)).Append(Math.Clamp(total, 0, 10));
                    var bytes = BitConverter.GetBytes(total);
                    var id = Guid.Parse("00000000-0000-0000-0000-000000000001");
                    var big = BigInteger.Parse("42");
                    e.Say(text.ToString());
                    e.Say(bytes.Length.ToString());
                    e.Say(id.ToString());
                    e.Say(big.ToString());
                }
            }
            """;

        var result = ScriptTestApi.SharedCompiler.Compile(ScriptRequests.One(source, ScriptTestApi.Reference));

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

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

        var result = ScriptTestApi.SharedCompiler.Compile(ScriptRequests.One(source, ScriptTestApi.Reference));

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static ScriptDiagnostic AssertBlocked(
        string body,
        string usings,
        string expectedCode,
        string path = "MagicChest.cs"
    )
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

    private static ScriptDiagnostic AssertBlockedSource(
        string source,
        string expectedCode,
        string path = "MagicChest.cs"
    )
    {
        var result = ScriptTestApi.SharedCompiler.Compile(ScriptRequests.One(source, ScriptTestApi.Reference, path));

        Assert.False(result.Success, ScriptTestApi.Describe(result));
        Assert.Empty(result.AssemblyBytes);
        var matches = result
            .Diagnostics.Where(item =>
                item.Severity == DiagnosticSeverity.Error
                && string.Equals(item.Code, expectedCode, StringComparison.Ordinal)
            )
            .ToArray();
        Assert.True(matches.Length > 0, ScriptTestApi.Describe(result));
        var diagnostic = matches[0];
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.True(diagnostic.Line > 0, "The diagnostic names a line.");
        Assert.True(diagnostic.Column > 0, "The diagnostic names a column.");
        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Suggestion), "The diagnostic names a suggestion.");
        return diagnostic;
    }
}
