namespace CryBits.CodeGen.Tests.Harness;

/// <summary>
/// The kitchen-sink protocol, generated and compiled once per test session so
/// round-trip and decode-failure tests share one loaded assembly.
/// </summary>
internal static class KitchenSink
{
    /// <summary>Fully qualified name of the generated strongly typed driver.</summary>
    internal const string DriverType = "CryBits.CodeGen.Tests.Generated.KitchenSinkDriver";

    private static readonly System.Lazy<GeneratorRun> LazyRun = new System.Lazy<GeneratorRun>(
        () => GeneratorHarness.Run(("schemas/kitchen_sink.cbs", TestSchemas.KitchenSink)));

    private static readonly System.Lazy<CompiledProtocol> LazyProtocol = new System.Lazy<CompiledProtocol>(
        () => CompiledProtocol.Create(Run.Source, TestSchemas.KitchenSinkDriver));

    /// <summary>The generator run for the kitchen-sink schema.</summary>
    internal static GeneratorRun Run => LazyRun.Value;

    /// <summary>The compiled kitchen-sink protocol.</summary>
    internal static CompiledProtocol Protocol => LazyProtocol.Value;
}
