using CryBits.Core.Diagnostics;

namespace CryBits.Core.Tests.Diagnostics;

public sealed class DiagnosticBagTests
{
    private static Diagnostic Info(string code) => new(code, DiagnosticSeverity.Info, "info");

    private static Diagnostic Warning(string code) => new(code, DiagnosticSeverity.Warning, "warning");

    private static Diagnostic Error(string code) => new(code, DiagnosticSeverity.Error, "error");

    [Fact]
    public void EmptyBag_HasNoDiagnostics()
    {
        var bag = new DiagnosticBag();

        Assert.Equal(0, bag.Count);
        Assert.Equal(0, bag.ErrorCount);
        Assert.Equal(0, bag.WarningCount);
        Assert.False(bag.HasErrors);
        Assert.Empty(bag.Items);
    }

    [Fact]
    public void Add_CountsEachSeverity()
    {
        var bag = new DiagnosticBag();

        bag.Add(Info("a"));
        bag.Add(Warning("b"));
        bag.Add(Error("c"));
        bag.Add(Error("d"));

        Assert.Equal(4, bag.Count);
        Assert.Equal(1, bag.WarningCount);
        Assert.Equal(2, bag.ErrorCount);
        Assert.True(bag.HasErrors);
    }

    [Fact]
    public void Add_WithoutErrorsDoesNotReportErrors()
    {
        var bag = new DiagnosticBag();

        bag.Add(Info("a"));
        bag.Add(Warning("b"));

        Assert.False(bag.HasErrors);
        Assert.Equal(2, bag.Count);
    }

    [Fact]
    public void Items_PreserveInsertionOrder()
    {
        var bag = new DiagnosticBag();
        Diagnostic[] expected = [Error("first"), Warning("second"), Info("third")];

        foreach (var diagnostic in expected)
        {
            bag.Add(diagnostic);
        }

        Assert.Equal(expected, bag.Items.ToArray());
    }

    [Fact]
    public void AddRange_AddsEverythingInOrder()
    {
        var bag = new DiagnosticBag();
        Diagnostic[] diagnostics = [Info("a"), Warning("b"), Error("c")];

        bag.AddRange(diagnostics);

        Assert.Equal(3, bag.Count);
        Assert.Equal(1, bag.WarningCount);
        Assert.Equal(1, bag.ErrorCount);
        Assert.Equal(diagnostics, bag.Items.ToArray());
    }

    [Fact]
    public void AddRange_AcceptsLazySequences()
    {
        var bag = new DiagnosticBag();

        bag.AddRange(Enumerable.Range(0, 10).Select(index => Info($"item.{index}")));

        Assert.Equal(10, bag.Count);
        Assert.Equal(0, bag.ErrorCount);
    }

    [Fact]
    public void Items_IsAReadOnlyViewThatCannotBeCastToAList()
    {
        var bag = new DiagnosticBag();
        bag.Add(Error("a"));

        Assert.IsType<System.Collections.ObjectModel.ReadOnlyCollection<Diagnostic>>(bag.Items);
        Assert.False(bag.Items is List<Diagnostic>);
        Assert.Single(bag.Items);

        // The view stays live, so a caller that keeps it sees later additions.
        bag.Add(Info("b"));

        Assert.Equal(2, bag.Items.Count);
        Assert.Equal(bag.Count, bag.Items.Count);
    }

    [Fact]
    public void Items_ReflectsClear()
    {
        var bag = new DiagnosticBag();
        bag.AddRange([Error("a"), Warning("b")]);
        var items = bag.Items;

        bag.Clear();

        Assert.Empty(items);
        Assert.Empty(bag.Items);
        Assert.Equal(0, bag.Count);
    }

    [Fact]
    public void AddRange_RejectsNull()
    {
        var bag = new DiagnosticBag();

        Assert.Throws<ArgumentNullException>(() => bag.AddRange(null!));
    }

    [Fact]
    public void Clear_ResetsItemsAndCounts()
    {
        var bag = new DiagnosticBag();
        bag.AddRange([Error("a"), Warning("b"), Info("c")]);

        bag.Clear();

        Assert.Equal(0, bag.Count);
        Assert.Equal(0, bag.ErrorCount);
        Assert.Equal(0, bag.WarningCount);
        Assert.False(bag.HasErrors);
        Assert.Empty(bag.Items);

        bag.Add(Warning("after clear"));

        Assert.Equal(1, bag.Count);
        Assert.Equal(1, bag.WarningCount);
        Assert.False(bag.HasErrors);
    }

    [Fact]
    public void Diagnostic_KeepsTheOptionalSource()
    {
        var diagnostic = new Diagnostic("content.map.invalid", DiagnosticSeverity.Error, "Invalid map.", "map:42");

        Assert.Equal("content.map.invalid", diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("Invalid map.", diagnostic.Message);
        Assert.Equal("map:42", diagnostic.Source);
        Assert.Null(new Diagnostic("code", DiagnosticSeverity.Info, "message").Source);
    }

    [Fact]
    public void Diagnostic_IsAValueWithEquality()
    {
        var first = new Diagnostic("code", DiagnosticSeverity.Warning, "message", "source");
        var second = new Diagnostic("code", DiagnosticSeverity.Warning, "message", "source");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, second with { Severity = DiagnosticSeverity.Error });
    }

    [Fact]
    public void SeverityValues_AreStable()
    {
        Assert.Equal(0, (int)DiagnosticSeverity.Info);
        Assert.Equal(1, (int)DiagnosticSeverity.Warning);
        Assert.Equal(2, (int)DiagnosticSeverity.Error);
    }
}
