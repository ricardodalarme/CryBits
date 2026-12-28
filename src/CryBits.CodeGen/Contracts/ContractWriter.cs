using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CryBits.CodeGen.Contracts;

/// <summary>Writes the <c>Write</c> and <c>Read</c> of one contract type.</summary>
internal sealed class ContractWriter
{
    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat;

    private readonly INamedTypeSymbol _root;
    private readonly List<ContractProblem> _problems = [];
    private readonly StringBuilder _write = new();
    private readonly StringBuilder _read = new();
    private readonly List<ITypeSymbol> _open = [];
    private int _locals;

    private ContractWriter(INamedTypeSymbol root)
    {
        _root = root;
    }

    public static ContractModel Build(INamedTypeSymbol type, bool partialRequired)
    {
        var hint = type.ToDisplayString().Replace('<', '_').Replace('>', '_') + ".Wire.g.cs";
        var writer = new ContractWriter(type);
        var none = Array.Empty<ContractProblem>();

        var notPartial = Chain(type).FirstOrDefault(t => !IsPartial(t));
        if (notPartial is not null)
        {
            if (!partialRequired)
            {
                return new ContractModel(hint, null, none);
            }

            writer.Report(
                ContractDiagnostics.NotPartial,
                notPartial,
                $"Declare {notPartial.Name} as partial, so its serializer can be generated into it."
            );
            return new ContractModel(hint, null, writer._problems);
        }

        if (Chain(type).Any(t => t.IsGenericType))
        {
            writer.Report(
                ContractDiagnostics.CannotBuild,
                type,
                $"{type.Name} is generic; a contract has one fixed layout."
            );
            return new ContractModel(hint, null, writer._problems);
        }

        writer._open.Add(type);
        var result = writer.Object(type, "value");
        return new ContractModel(hint, writer._problems.Count == 0 ? writer.Source(result) : null, writer._problems);
    }

    private static IEnumerable<INamedTypeSymbol> Chain(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            yield return current;
        }
    }

    private static bool IsPartial(INamedTypeSymbol type) =>
        type
            .DeclaringSyntaxReferences.Select(r => r.GetSyntax())
            .OfType<TypeDeclarationSyntax>()
            .Any(d => d.Modifiers.Any(SyntaxKind.PartialKeyword));

    private void Report(DiagnosticDescriptor descriptor, ISymbol symbol, string message)
    {
        // Errors point at the member when it is in this compilation, and at the contract otherwise.
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource) ?? _root.Locations[0];
        _problems.Add(new ContractProblem(descriptor, location, message));
    }

    private string Next() => "v" + _locals++;

    /// <summary>Emits every member of a struct and returns the local that holds the rebuilt value.</summary>
    private string Object(INamedTypeSymbol type, string source)
    {
        var members = Members(type);
        var constructor = type
            .InstanceConstructors.Where(c =>
                c.Parameters.Length > 0 && Usable(c) && c.Parameters.All(p => members.Any(m => Matches(m, p)))
            )
            .OrderByDescending(c => c.Parameters.Length)
            .FirstOrDefault();

        var locals = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        foreach (var (member, memberType) in members)
        {
            var copy = Next();
            _write
                .Append("var ")
                .Append(copy)
                .Append(" = ")
                .Append(source)
                .Append(".@")
                .Append(member.Name)
                .AppendLine(";");
            locals[member] = Value(memberType, copy, member);
        }

        var arguments = constructor is null
            ? ""
            : string.Join(", ", constructor.Parameters.Select(p => locals[members.First(m => Matches(m, p)).Member]));
        var rest = members.Where(m => constructor is null || !constructor.Parameters.Any(p => Matches(m, p))).ToList();
        foreach (var (member, _) in rest.Where(m => !Settable(m.Member)))
        {
            Report(
                ContractDiagnostics.CannotBuild,
                member,
                $"{type.Name}.{member.Name} cannot be set when reading: add 'init' or a constructor parameter named after it."
            );
        }

        var result = Next();
        _read
            .Append("var ")
            .Append(result)
            .Append(" = new ")
            .Append(type.ToDisplayString(Full))
            .Append('(')
            .Append(arguments)
            .Append(')');
        if (rest.Count > 0)
        {
            _read
                .Append(" { ")
                .Append(string.Join(", ", rest.Select(m => $"@{m.Member.Name} = {locals[m.Member]}")))
                .Append(" }");
        }

        _read.AppendLine(";");
        return result;
    }

    private static bool Matches((ISymbol Member, ITypeSymbol Type) member, IParameterSymbol parameter) =>
        string.Equals(member.Member.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
        && SymbolEqualityComparer.Default.Equals(member.Type, parameter.Type);

    private bool Usable(ISymbol symbol) =>
        symbol.DeclaredAccessibility is Accessibility.Public
        || (
            symbol.DeclaredAccessibility is Accessibility.Internal
            && SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, _root.ContainingAssembly)
        );

    private bool Settable(ISymbol member) =>
        member switch
        {
            IFieldSymbol field => !field.IsReadOnly,
            IPropertySymbol property => property.SetMethod is { } set && Usable(set),
            _ => false,
        };

    /// <summary>The stored members of a struct, in declaration order. Private state is an error.</summary>
    private List<(ISymbol Member, ITypeSymbol Type)> Members(INamedTypeSymbol type)
    {
        var members = new List<(ISymbol, ITypeSymbol)>();
        var parameters = type.InstanceConstructors.SelectMany(c => c.Parameters).ToList();
        foreach (var member in type.GetMembers().Where(m => !m.IsStatic))
        {
            switch (member)
            {
                case IFieldSymbol field
                    when field.AssociatedSymbol is null && !field.IsImplicitlyDeclared && Usable(field):
                    members.Add((field, field.Type));
                    break;

                // A computed property is neither settable nor a constructor parameter, so it is not data.
                case IPropertySymbol property
                    when !property.IsIndexer
                        && Usable(property)
                        && property.GetMethod is not null
                        && (
                            property.SetMethod is not null
                            || parameters.Any(p => Matches((property, property.Type), p))
                            || IsStored(type, property)
                        ):
                    members.Add((property, property.Type));
                    break;
            }
        }

        // Every private field has to be the storage of a member that travels, or reading would lose it.
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && !Usable(f)))
        {
            // A referenced assembly shows the storage of an auto-property only by its name.
            var name = field.AssociatedSymbol?.Name
                ?? (
                    field.Name.StartsWith("<", StringComparison.Ordinal)
                        ? field.Name.Substring(1, field.Name.IndexOf('>') - 1)
                        : field.Name
                );
            if (!members.Exists(m => m.Item1.Name == name))
            {
                Report(
                    ContractDiagnostics.CannotBuild,
                    field,
                    $"{type.Name}.{name} is private state, which cannot travel."
                );
            }
        }

        return members;
    }

    private static bool IsStored(INamedTypeSymbol type, IPropertySymbol property) =>
        type.GetMembers()
            .OfType<IFieldSymbol>()
            .Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property));

    /// <summary>Emits one value held in <paramref name="source"/> and returns the local it is read into.</summary>
    private string Value(ITypeSymbol type, string source, ISymbol at)
    {
        var result = Next();
        var primitive = Primitive(type);
        if (primitive is not null)
        {
            _write.Append("writer.").Append(primitive).Append('(').Append(source).AppendLine(");");
            _read.Append("var ").Append(result).Append(" = reader.").Append(primitive).AppendLine("();");
            return result;
        }

        var name = type.ToDisplayString(Full);
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } enumeration)
        {
            Enumeration(enumeration, Primitive(underlying)!, source, result);
            return result;
        }

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            var copy = Next();
            _write
                .Append("writer.Bool(")
                .Append(source)
                .Append(".HasValue);\nif (")
                .Append(source)
                .Append(" is { } ")
                .Append(copy)
                .AppendLine(")\n{");
            _read.Append(name).Append(' ').Append(result).AppendLine(" = null;\nif (reader.Bool())\n{");
            var inner = Value(nullable.TypeArguments[0], copy, at);
            _write.AppendLine("}");
            _read.Append(result).Append(" = ").Append(inner).AppendLine(";\n}");
            return result;
        }

        if (
            type is INamedTypeSymbol { Name: "ImmutableArray", TypeArguments.Length: 1 } list
            && list.ContainingNamespace.ToDisplayString() == "System.Collections.Immutable"
        )
        {
            var element = list.TypeArguments[0];
            var item = Next();
            var count = Next();
            var builder = Next();
            var index = Next();
            _write
                .Append("writer.Count(")
                .Append(source)
                .Append(".IsDefault ? 0 : ")
                .Append(source)
                .Append(".Length);\nif (!")
                .Append(source)
                .Append(".IsDefault)\nforeach (var ")
                .Append(item)
                .Append(" in ")
                .Append(source)
                .AppendLine(")\n{");
            _read
                .Append("var ")
                .Append(count)
                .Append(" = reader.Count();\nvar ")
                .Append(builder)
                .Append(" = global::System.Collections.Immutable.ImmutableArray.CreateBuilder<")
                .Append(element.ToDisplayString(Full))
                .Append(">(")
                .Append(count)
                .Append(");\nfor (var ")
                .Append(index)
                .Append(" = 0; ")
                .Append(index)
                .Append(" < ")
                .Append(count)
                .Append("; ")
                .Append(index)
                .AppendLine("++)\n{");
            var entry = Value(element, item, at);
            _write.AppendLine("}");
            _read.Append(builder).Append(".Add(").Append(entry).AppendLine(");\n}");
            _read.Append("var ").Append(result).Append(" = ").Append(builder).AppendLine(".MoveToImmutable();");
            return result;
        }

        if (
            type is INamedTypeSymbol { TypeKind: TypeKind.Struct } nested
            && !_open.Contains(nested, SymbolEqualityComparer.Default)
        )
        {
            if (InlineLength(nested) is { } length)
            {
                Inline(nested, length, source, result, at);
                return result;
            }

            // Types of the runtime keep their state private; only the ones handled above can travel.
            var space = nested.ContainingNamespace.ToDisplayString();
            if (space != "System" && !space.StartsWith("System.", StringComparison.Ordinal) && Usable(nested))
            {
                _open.Add(nested);
                var built = Object(nested, source);
                _open.RemoveAt(_open.Count - 1);
                return built;
            }
        }

        Report(
            ContractDiagnostics.UnsupportedMember,
            at,
            $"{at.ContainingType?.Name}.{at.Name} has type {type.ToDisplayString()}, which cannot travel. Use an integer, "
                + "bool, char, string, Guid, enum, a struct of these, ImmutableArray<T> or an inline array."
        );
        return "default";
    }

    private static string? Primitive(ITypeSymbol type) =>
        type.SpecialType switch
        {
            SpecialType.System_Boolean => "Bool",
            SpecialType.System_Byte => "Byte",
            SpecialType.System_SByte => "SByte",
            SpecialType.System_Int16 => "Int16",
            SpecialType.System_UInt16 => "UInt16",
            SpecialType.System_Char => "Char",
            SpecialType.System_Int32 => "Int32",
            SpecialType.System_UInt32 => "UInt32",
            SpecialType.System_Int64 => "Int64",
            SpecialType.System_UInt64 => "UInt64",
            SpecialType.System_String => "String",
            _ => type.ToDisplayString() switch
            {
                "System.Guid" => "Guid",
                "System.ReadOnlyMemory<byte>" => "Bytes",
                "CryBits.Core.Hashing.ContentHash" => "Hash",
                "CryBits.Core.Ids.EntityHandle" => "Entity",
                _ => null,
            },
        };

    private void Enumeration(INamedTypeSymbol type, string primitive, string source, string result)
    {
        var name = type.ToDisplayString(Full);
        var underlying = type.EnumUnderlyingType!.ToDisplayString(Full);
        _write
            .Append("writer.")
            .Append(primitive)
            .Append("((")
            .Append(underlying)
            .Append(')')
            .Append(source)
            .AppendLine(");");
        _read
            .Append("var ")
            .Append(result)
            .Append(" = (")
            .Append(name)
            .Append(")reader.")
            .Append(primitive)
            .AppendLine("();");

        var values = type.GetMembers()
            .OfType<IFieldSymbol>()
            .Where(f => f.HasConstantValue)
            .GroupBy(f => f.ConstantValue)
            .Select(g => $"{name}.@{g.First().Name}")
            .ToList();
        var flags = type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");

        // A value the enum does not name is bad input, not a new case for the simulation to meet.
        var bad =
            values.Count == 0 ? "true"
            : flags ? $"({result} & ~({string.Join(" | ", values)})) != 0"
            : $"!({result} is {string.Join(" or ", values)})";
        _read.Append("if (").Append(bad).AppendLine(")\n{\nreader.Fail();\n}");
    }

    private static int? InlineLength(INamedTypeSymbol type) =>
        type.GetAttributes()
            .FirstOrDefault(a =>
                a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute"
            )
            ?.ConstructorArguments[0]
            .Value as int?;

    private void Inline(INamedTypeSymbol type, int length, string source, string result, ISymbol at)
    {
        var element = type.GetMembers().OfType<IFieldSymbol>().First(f => !f.IsStatic);
        var index = Next();
        var item = Next();
        var header = $"for (var {index} = 0; {index} < {length}; {index}++)\n{{";
        _write
            .AppendLine(header)
            .Append("var ")
            .Append(item)
            .Append(" = ")
            .Append(source)
            .Append('[')
            .Append(index)
            .AppendLine("];");
        _read.Append("var ").Append(result).Append(" = default(").Append(type.ToDisplayString(Full)).AppendLine(");");
        _read.AppendLine(header);
        var read = Value(element.Type, item, at);
        _write.AppendLine("}");
        _read.Append(result).Append('[').Append(index).Append("] = ").Append(read).AppendLine(";\n}");
    }

    private string Source(string result)
    {
        var text = new StringBuilder("// <auto-generated/>\n#nullable enable\n");
        var space = _root.ContainingNamespace;
        if (!space.IsGlobalNamespace)
        {
            text.Append("namespace ").Append(space.ToDisplayString()).AppendLine(";");
        }

        var self = _root.ToDisplayString(Full);
        var chain = Chain(_root).Reverse().ToList();
        foreach (var type in chain)
        {
            var keyword = type.IsRecord
                ? type.TypeKind == TypeKind.Struct
                    ? "record struct"
                    : "record"
                : type.TypeKind == TypeKind.Struct
                    ? "struct"
                    : type.TypeKind == TypeKind.Interface
                        ? "interface"
                        : "class";
            text.Append("partial ").Append(keyword).Append(" @").Append(type.Name);
            if (SymbolEqualityComparer.Default.Equals(type, _root))
            {
                text.Append(" : global::CryBits.Contracts.Modules.Wire.IWireContract<").Append(self).Append('>');
            }

            text.AppendLine("\n{");
        }

        text.Append("public static void Write(ref global::CryBits.Contracts.Modules.Wire.WireWriter writer, in ")
            .Append(self)
            .Append(" value)\n{\n")
            .Append(_write)
            .AppendLine("}");
        text.Append("public static ")
            .Append(self)
            .Append(" Read(ref global::CryBits.Contracts.Modules.Wire.WireReader reader)\n{\n")
            .Append(_read)
            .Append("return ")
            .Append(result)
            .AppendLine(";\n}");

        foreach (var _ in chain)
        {
            text.AppendLine("}");
        }

        return text.ToString();
    }
}
