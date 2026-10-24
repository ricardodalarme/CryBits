using CryBits.Content.Tests.Validation;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Workspace;

/// <summary>Verifies the workspace boundary: no IO, network, server, or legacy dependency.</summary>
public sealed class WorkspaceBoundaryTests
{
    /// <summary>The workspace assembly references only the content stack and the base class library.</summary>
    [Fact]
    public void Assembly_has_no_forbidden_references()
    {
        var references = typeof(ContentWorkspace).Assembly
            .GetReferencedAssemblies()
            .Select(static reference => reference.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(
            references,
            static name =>
                name.StartsWith("CryBits.Net", StringComparison.Ordinal) ||
                name.StartsWith("CryBits.Protocol", StringComparison.Ordinal) ||
                name.StartsWith("CryBits.Simulation", StringComparison.Ordinal) ||
                name.StartsWith("CryBits.Persistence", StringComparison.Ordinal) ||
                name.StartsWith("CryBits.Legacy", StringComparison.Ordinal) ||
                name.StartsWith("System.Net", StringComparison.Ordinal) ||
                name.StartsWith("System.IO", StringComparison.Ordinal) ||
                name.StartsWith("System.Data", StringComparison.Ordinal) ||
                name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));

        Assert.Contains("CryBits.Content", references);
        Assert.Contains("CryBits.Content.Compiler", references);
    }

    /// <summary>Document paths distinguish definition kinds and chunk coordinates.</summary>
    [Fact]
    public void Document_paths_are_typed_and_stable()
    {
        var shared = ValidationTestData.ItemId.Value;
        var classPath = DocumentPath.Definition(new ContentId<CryBits.Content.Definitions.ClassDefinition>(shared));
        var itemPath = DocumentPath.Definition(new ContentId<CryBits.Content.Definitions.ItemDefinition>(shared));
        var firstChunk = DocumentPath.Chunk(ValidationTestData.FirstMapId, new ChunkCoord(0, 0));
        var secondChunk = DocumentPath.Chunk(ValidationTestData.FirstMapId, new ChunkCoord(0, 1));

        Assert.NotEqual(classPath, itemPath);
        Assert.NotEqual(firstChunk, secondChunk);
        Assert.Equal(DocumentPath.Rules(), DocumentPath.Rules());
        Assert.Equal("rules", DocumentPath.Rules().ToString());
        Assert.Equal(DocumentKind.None, default(DocumentPath).Kind);
        Assert.True(default(DocumentPath).CompareTo(DocumentPath.Rules()) < 0);
    }

    /// <summary>An edit never mutates the base snapshot or its document instances.</summary>
    [Fact]
    public void Base_catalogs_are_immutable_across_edits()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(baseSnapshot);
        var item = baseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId);

        workspace.Apply(
            new CryBits.Content.Workspace.Editing.UpdateDefinitionEdit<CryBits.Content.Definitions.ItemDefinition>(
                ValidationTestData.ItemId,
                item with { MaxStack = 7 }));

        Assert.Equal(99, baseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId).MaxStack);
        Assert.Equal(99, item.MaxStack);
        Assert.Equal(baseSnapshot.Definitions.Items.Count, workspace.BaseSnapshot.Definitions.Items.Count);
    }
}
