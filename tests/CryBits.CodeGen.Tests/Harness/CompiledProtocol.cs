using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace CryBits.CodeGen.Tests.Harness;

/// <summary>
/// A generated protocol compiled into an in-memory assembly, with helpers to
/// create payloads and invoke the generated codecs by reflection.
/// </summary>
internal sealed class CompiledProtocol
{
    private static int _assemblyCounter;

    private readonly Assembly _assembly;

    private CompiledProtocol(Assembly assembly, ImmutableArray<Diagnostic> diagnostics)
    {
        _assembly = assembly;
        Diagnostics = diagnostics;
    }

    /// <summary>Diagnostics produced while compiling the generated source and driver.</summary>
    internal ImmutableArray<Diagnostic> Diagnostics { get; }

    /// <summary>Compilation options that match the product build.</summary>
    internal static CSharpCompilationOptions DefaultOptions()
    {
        return new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Debug,
            nullableContextOptions: NullableContextOptions.Enable,
            deterministic: true);
    }

    /// <summary>Compiles generated source (plus an optional driver) and loads it.</summary>
    /// <param name="generatedSource">Generated protocol source.</param>
    /// <param name="driverSource">Optional strongly typed driver source.</param>
    /// <param name="options">Compilation options; the product defaults when omitted.</param>
    /// <returns>The loaded protocol.</returns>
    internal static CompiledProtocol Create(
        string generatedSource,
        string? driverSource = null,
        CSharpCompilationOptions? options = null)
    {
        var trees = ImmutableArray.CreateBuilder<SyntaxTree>(driverSource is null ? 1 : 2);
        trees.Add(CSharpSyntaxTree.ParseText(generatedSource, GeneratorHarness.ParseOptions, path: "Protocol.Generated.g.cs"));
        if (driverSource is not null)
        {
            trees.Add(CSharpSyntaxTree.ParseText(driverSource, GeneratorHarness.ParseOptions, path: "Driver.cs"));
        }

        int index = System.Threading.Interlocked.Increment(ref _assemblyCounter);
        var compilation = CSharpCompilation.Create(
            "CryBits.Networking.GeneratedTests" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            trees.ToImmutable(),
            MetadataReferences.All,
            options ?? DefaultOptions());

        using var stream = new System.IO.MemoryStream();
        EmitResult emitted = compilation.Emit(stream);
        return new CompiledProtocol(Assembly.Load(stream.ToArray()), emitted.Diagnostics);
    }

    /// <summary>Finds a generated payload type.</summary>
    /// <param name="name">Message name.</param>
    /// <returns>The generated payload type.</returns>
    internal Type Payload(string name)
    {
        return _assembly.GetType("CryBits.Networking.Messages." + name, throwOnError: true)!;
    }

    /// <summary>Finds a type in this generated assembly.</summary>
    /// <param name="fullName">Fully qualified type name.</param>
    /// <returns>The type.</returns>
    internal Type Type(string fullName)
    {
        return _assembly.GetType(fullName, throwOnError: true)!;
    }

    /// <summary>Reads a public static field.</summary>
    /// <param name="typeName">Fully qualified type name.</param>
    /// <param name="fieldName">Field name.</param>
    /// <returns>The field value.</returns>
    internal object? ReadStaticField(string typeName, string fieldName)
    {
        return Type(typeName).GetField(fieldName, BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
    }

    /// <summary>Invokes a public static method on a driver type.</summary>
    /// <param name="fullTypeName">Fully qualified driver type name.</param>
    /// <param name="methodName">Method name.</param>
    /// <param name="arguments">Method arguments.</param>
    /// <returns>The return value.</returns>
    internal object? Invoke(string fullTypeName, string methodName, params object?[] arguments)
    {
        MethodInfo method = Type(fullTypeName).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)
            ?? throw new System.InvalidOperationException(fullTypeName + "." + methodName + " was not generated.");
        return method.Invoke(null, arguments);
    }

    /// <summary>Encodes a boxed payload through its generated <c>WriteTo</c>.</summary>
    /// <param name="payload">Boxed generated payload.</param>
    /// <returns>Encoded bytes.</returns>
    internal byte[] Encode(object payload)
    {
        var writer = new System.Buffers.ArrayBufferWriter<byte>();
        payload.GetType().GetMethod("WriteTo", BindingFlags.Public | BindingFlags.Instance)!.Invoke(payload, new object[] { writer });
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Reads a payload property from a boxed generated payload.</summary>
    /// <param name="payload">Boxed generated payload.</param>
    /// <param name="propertyName">Property name.</param>
    /// <returns>The property value.</returns>
    internal object? ReadProperty(object payload, string propertyName)
    {
        PropertyInfo property = payload.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new System.InvalidOperationException(propertyName + " was not generated.");
        return property.GetValue(payload);
    }
}
