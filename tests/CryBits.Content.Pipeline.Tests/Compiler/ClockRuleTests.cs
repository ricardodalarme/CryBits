using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Diagnostics;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Clock rule validation during authoring compilation.</summary>
public sealed class ClockRuleTests
{
    [Theory]
    [InlineData(19, 19)]
    [InlineData(20, 6)]
    public void Clock_rejects_dawn_at_or_after_dusk(int dawnHour, int duskHour)
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var rules = files.Authoring["rules.json"];
            files.Authoring["rules.json"] = rules.Insert(
                rules.IndexOf('{') + 1,
                $"\n  \"clock\": {{ \"dayMinutes\": 24, \"startHour\": 8, \"dawnHour\": {dawnHour}, \"duskHour\": {duskHour}, \"nightDarkness\": 75 }},");
        });

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                CompilerTestWorkspace.Revision,
                ContentSchemaVersion.Current));

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.InvalidValue
                && diagnostic.Message.Contains("dawnHour", StringComparison.Ordinal));
    }
}
