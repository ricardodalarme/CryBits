using System.Text.Json.Nodes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Reading;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Authored event commands survive the compiled bundle.</summary>
public sealed class EventCommandCompilationTests
{
    [Fact]
    public void Repeat_break_and_notice_compile_and_read_back()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["events"] = JsonNode.Parse(
                """
                [{ "id": "e1000000-0000-4000-8000-000000000001", "name": "class.warrior.name", "pages": [{ "commands": [
                  { "do": "repeat", "commands": [{ "do": "notice", "text": "class.warrior.name" }, { "do": "break" }] },
                  { "do": "end" }
                ] }] }]
                """
            );
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var (bytes, result) = workspace.CompileToBytes();
        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, decoded.Error?.Message);
        var page = Assert.Single(Assert.Single(decoded.Snapshot!.Definitions.Get<EventDefinition>().Items).Pages);
        var loop = Assert.IsType<RepeatCommand>(page.Commands[0]);
        Assert.Equal("class.warrior.name", Assert.IsType<NoticeCommand>(loop.Commands[0]).Text.Value);
        Assert.IsType<BreakCommand>(loop.Commands[1]);
        Assert.IsType<EndCommand>(page.Commands[1]);

        // Repeat jumps back to its start; break leaves past that jump.
        var program = EventProgram.Compile(page.Commands);
        Assert.Equal([1, 4, 1], [program[0].Jump, program[2].Jump, program[3].Jump]);
        Assert.IsType<EndCommand>(program[4].Command);
    }
}
