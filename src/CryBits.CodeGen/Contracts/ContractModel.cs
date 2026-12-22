using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace CryBits.CodeGen.Contracts;

/// <summary>What one contract type turns into. Compared by value, so unchanged types are not emitted again.</summary>
internal sealed class ContractModel : System.IEquatable<ContractModel>
{
    public ContractModel(string hintName, string? source, IReadOnlyList<ContractProblem> problems)
    {
        HintName = hintName;
        Source = source;
        Problems = problems;
    }

    public string HintName { get; }

    public string? Source { get; }

    public IReadOnlyList<ContractProblem> Problems { get; }

    public bool Equals(ContractModel? other) =>
        other is not null && HintName == other.HintName && Source == other.Source
        && Problems.SequenceEqual(other.Problems);

    public override bool Equals(object? obj) => Equals(obj as ContractModel);

    public override int GetHashCode() => HintName.GetHashCode() ^ (Source?.GetHashCode() ?? 0);
}

/// <summary>One error and where it is.</summary>
internal sealed class ContractProblem : System.IEquatable<ContractProblem>
{
    private readonly DiagnosticDescriptor _descriptor;
    private readonly string _message;
    private readonly string _path;
    private readonly TextSpan _span;
    private readonly LinePositionSpan _lines;

    public ContractProblem(DiagnosticDescriptor descriptor, Location location, string message)
    {
        _descriptor = descriptor;
        _message = message;
        var line = location.GetLineSpan();
        _path = line.Path ?? "";
        _span = location.SourceSpan;
        _lines = line.Span;
    }

    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(_descriptor, Location.Create(_path, _span, _lines), _message);

    public bool Equals(ContractProblem? other) =>
        other is not null && _descriptor.Id == other._descriptor.Id && _message == other._message
        && _path == other._path && _span == other._span && _lines == other._lines;

    public override bool Equals(object? obj) => Equals(obj as ContractProblem);

    public override int GetHashCode() => _message.GetHashCode();
}
