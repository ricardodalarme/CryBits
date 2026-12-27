using CryBits.Content.Definitions;
using System.Collections.Immutable;
using CryBits.Content.Bundles;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Reading;
using CryBits.Content.Pipeline.Bundles;
using static CryBits.Content.Pipeline.Tests.Compiler.CompilerTestWorkspace;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>The Gum interface project is compiled into the client lives of the bundle and checked.</summary>
public sealed class UiProjectCompilationTests
{
    private const string Game = """
        {
          "Name": "Game",
          "Version": 9,
          "DefaultCanvasWidth": 1280,
          "DefaultCanvasHeight": 720
        }
        """;

    private const string MainScreen = """
        {
          "Name": "Main",
          "States": [
            {
              "Name": "Default",
              "Variables": [
                {
                  "Name": "Frame.SourceFile",
                  "Type": "string",
                  "SetsValue": true,
                  "ValueAsString": "UISpriteSheet.png"
                },
                {
                  "Name": "Label.Font",
                  "Type": "string",
                  "SetsValue": true,
                  "ValueAsString": "Fonts/Test.ttf"
                },
                {
                  "Name": "Label.X",
                  "Type": "float",
                  "SetsValue": true,
                  "ValueAsFloat": 12.0
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void Line_endings_of_interface_files_do_not_change_the_bundle()
    {
        using var lineFeeds = CompilerTestWorkspace.Create(
            files => AddProject(files, MainScreen.ReplaceLineEndings("\n")));
        using var windows = CompilerTestWorkspace.Create(
            files => AddProject(files, MainScreen.ReplaceLineEndings("\r\n")));

        Assert.Equal(lineFeeds.CompileToBytes().Bytes, windows.CompileToBytes().Bytes);
    }

    [Fact]
    public void Gum_interface_files_are_stored_in_the_bundle_and_follow_edits()
    {
        using var workspace = CompilerTestWorkspace.Create(files => AddProject(files, MainScreen));

        var (firstBytes, firstResult) = workspace.CompileToBytes();
        var firstRead = ContentBundleReader.Read(firstBytes, firstResult.SchemaHash);
        Assert.True(firstRead.Success, firstRead.Error?.Message);
        ContentSection section = Assert.Single(
            firstRead.Bundle!.Sections,
            static candidate => candidate.Id == ContentSectionId.UiFiles);
        Assert.Equal((ushort)1, section.Version);
        ImmutableArray<ContentUiFile> files = UiFilesSectionReader.Read(section.Payload.Span);

        Assert.Equal(
            ["Fonts/Test.ttf", "Game.gumj", "Screens/Main.gusj", "UISpriteSheet.png"],
            files.Select(static file => file.Path).Where(static path => path != "hud.json").ToArray());
        Assert.Contains(files, static file => file.Path == "Screens/Main.gusj"
            && System.Text.Encoding.UTF8.GetString(file.Payload.Span).Contains("\"ValueAsFloat\": 12.0", StringComparison.Ordinal));

        // Moving a label in Gum edits the screen file; the compiled bundle changes with it.
        string moved = MainScreen.Replace("\"ValueAsFloat\": 12.0", "\"ValueAsFloat\": 48.0", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(workspace.AuthoringRoot, "ui", "Screens", "Main.gusj"), moved);
        var (secondBytes, secondResult) = workspace.CompileToBytes();

        Assert.NotEqual(firstResult.BundleHash, secondResult.BundleHash);
        var secondRead = ContentBundleReader.Read(secondBytes, secondResult.SchemaHash);
        Assert.True(secondRead.Success, secondRead.Error?.Message);
        ContentSection secondSection = Assert.Single(
            secondRead.Bundle!.Sections,
            static candidate => candidate.Id == ContentSectionId.UiFiles);
        ImmutableArray<ContentUiFile> movedFiles = UiFilesSectionReader.Read(secondSection.Payload.Span);
        Assert.Contains(movedFiles, static file => file.Path == "Screens/Main.gusj"
            && System.Text.Encoding.UTF8.GetString(file.Payload.Span).Contains("\"ValueAsFloat\": 48.0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_image_fails_the_check_with_the_referencing_and_missing_file()
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            AddProject(files, MainScreen);
            files.Authoring.Remove("ui/UISpriteSheet.png");
        });

        ContentCompileResult result = workspace.Compile(strict: false);

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static d => d.Code == CompileDiagnosticCodes.MissingUiFile);
        Assert.Equal("authoring/ui/Screens/Main.gusj", diagnostic.Source);
        Assert.Contains("ui/Screens/Main.gusj", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("UISpriteSheet.png", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("missing image", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_font_fails_the_check_with_the_referencing_and_missing_file()
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            AddProject(files, MainScreen);
            files.Authoring.Remove("ui/Fonts/Test.ttf");
        });

        ContentCompileResult result = workspace.Compile(strict: false);

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static d => d.Code == CompileDiagnosticCodes.MissingUiFile);
        Assert.Equal("authoring/ui/Screens/Main.gusj", diagnostic.Source);
        Assert.Contains("Fonts/Test.ttf", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("missing font", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_broken_gum_file_fails_the_check_and_names_the_file()
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            AddProject(files, MainScreen);
            files.Authoring["ui/Screens/Main.gusj"] = "{ not json";
        });

        ContentCompileResult result = workspace.Compile(strict: false);

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static d => d.Code == CompileDiagnosticCodes.BrokenUiFile);
        Assert.Equal("authoring/ui/Screens/Main.gusj", diagnostic.Source);
        Assert.Contains("ui/Screens/Main.gusj", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("not valid JSON", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bitmap_font_with_a_missing_page_is_reported_with_the_font_file()
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            AddProject(files, MainScreen);
            files.Authoring["ui/FontCache/Font14Test_Bold.fnt"] =
                "info face=\"Test\" size=14\ncommon lineHeight=16 base=13 scaleW=256 scaleH=256 pages=1 packed=0\npage id=0 file=\"Font14Test_Bold_0.png\"\nchar id=65 x=0 y=0 width=8 height=8 xoffset=0 yoffset=0 xadvance=8 page=0 chnl=15\n";
        });

        ContentCompileResult result = workspace.Compile(strict: false);

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static d => d.Code == CompileDiagnosticCodes.MissingUiFile);
        Assert.Equal("authoring/ui/FontCache/Font14Test_Bold.fnt", diagnostic.Source);
        Assert.Contains("Font14Test_Bold_0.png", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_binding_name_fails_the_check_with_the_file_and_name()
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            AddProject(files, MainScreen.Replace(
                "\"Name\": \"Label.Font\",",
                "\"Name\": \"Label.ValueName\",",
                StringComparison.Ordinal).Replace(
                "\"ValueAsString\": \"Fonts/Test.ttf\"",
                "\"ValueAsString\": \"bogus.value\"",
                StringComparison.Ordinal));
        });

        ContentCompileResult result = workspace.Compile(strict: false);

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics, static d => d.Code == CompileDiagnosticCodes.UnknownUiBinding);
        Assert.Equal("authoring/ui/Screens/Main.gusj", diagnostic.Source);
        Assert.Contains("bogus.value", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("ValueName", diagnostic.Message, StringComparison.Ordinal);

        // A game that declares the name may use it.
        var declared = ContentVocabulary.BuiltIn.WithWindowName("ValueName", "bogus.value");
        Assert.DoesNotContain(
            workspace.Compile(strict: false, effects: declared).Diagnostics,
            static d => d.Code == CompileDiagnosticCodes.UnknownUiBinding);
    }

    private static void AddProject(WorkspaceFiles files, string mainScreen)
    {
        files.Authoring["ui/Game.gumj"] = Game;
        files.Authoring["ui/Screens/Main.gusj"] = mainScreen;
        files.Authoring["ui/UISpriteSheet.png"] = "present image bytes";
        files.Authoring["ui/Fonts/Test.ttf"] = "present font bytes";
    }
}
