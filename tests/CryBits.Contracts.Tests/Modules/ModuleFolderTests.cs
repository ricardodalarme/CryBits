using System.Reflection;
using System.Runtime.Loader;
using CryBits.Contracts.Modules;
using Mining.Shared;
using Xunit;

namespace CryBits.Contracts.Tests.Modules;

public interface IOrderedPart;

public sealed class AlphaPart : IOrderedPart;

public sealed class ZuluPart : IOrderedPart;

public interface IBrokenPart;

public sealed class BrokenPart : IBrokenPart
{
    public BrokenPart() => throw new InvalidOperationException("boom");
}

public sealed class ModuleFolderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("crybits-module-folder");

    public void Dispose() => _folder.Delete(recursive: true);

    private DirectoryInfo Modules() => _folder.CreateSubdirectory(ModuleFolder.Name);

    private static CopyAssembly Copy(string sourceName, string targetName)
    {
        var source = Path.Combine(Path.GetDirectoryName(typeof(ModuleFolderTests).Assembly.Location)!, sourceName);
        return new CopyAssembly(source, targetName);
    }

    [Fact]
    public void A_game_without_a_modules_folder_has_no_modules()
    {
        Assert.Empty(ModuleFolder.Load(_folder.FullName));
    }

    [Fact]
    public void Assemblies_load_in_file_name_order()
    {
        var modules = Modules();
        var first = Copy("ZstdSharp.dll", "a.dll");
        var second = Copy("Microsoft.Bcl.AsyncInterfaces.dll", "b.dll");
        File.Copy(first.Source, Path.Combine(modules.FullName, "a.dll"));
        File.Copy(second.Source, Path.Combine(modules.FullName, "b.dll"));

        var loaded = ModuleFolder.Load(_folder.FullName);

        Assert.Equal(
            [AssemblyName.GetAssemblyName(first.Source).Name, AssemblyName.GetAssemblyName(second.Source).Name],
            loaded.Select(a => a.GetName().Name));
    }

    [Fact]
    public void A_module_referencing_a_missing_side_is_left_unloaded()
    {
        var source = Path.Combine(
            Path.GetDirectoryName(typeof(MiningShared).Assembly.Location)!, "Mining.Shared.dll");
        File.Copy(source, Path.Combine(Modules().FullName, "Mining.Shared.dll"));

        var withoutSkip = ModuleFolder.Load(_folder.FullName);
        var withSkip = ModuleFolder.Load(_folder.FullName, "CryBits.Contracts");

        Assert.NotEmpty(withoutSkip);
        Assert.Empty(withSkip);
        Assert.DoesNotContain(
            AssemblyLoadContext.Default.Assemblies,
            a => a.Location == Path.Combine(_folder.FullName, ModuleFolder.Name, "Mining.Shared.dll"));
    }

    [Fact]
    public void A_bad_assembly_is_named_in_the_error()
    {
        File.WriteAllText(Path.Combine(Modules().FullName, "broken.dll"), "not an assembly");

        var error = Assert.Throws<ModuleException>(() => ModuleFolder.Load(_folder.FullName));

        Assert.Contains("broken.dll", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_finds_types_in_name_order()
    {
        var parts = ModuleFolder.Create<IOrderedPart>([typeof(AlphaPart).Assembly]);

        Assert.Equal([typeof(AlphaPart), typeof(ZuluPart)], parts.Select(p => p.GetType()));
    }

    [Fact]
    public void Create_names_the_module_and_type_when_a_constructor_fails()
    {
        var error = Assert.Throws<ModuleException>(
            () => ModuleFolder.Create<IBrokenPart>([typeof(BrokenPart).Assembly]).ToList());

        Assert.Contains("BrokenPart", error.Message, StringComparison.Ordinal);
        Assert.Contains("boom", error.Message, StringComparison.Ordinal);
        Assert.Contains("CryBits.Contracts.Tests", error.Message, StringComparison.Ordinal);
    }

    private sealed record CopyAssembly(string Source, string Target);
}
