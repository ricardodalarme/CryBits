using System.Reflection;
using CryBits.Contracts.Modules;
using Mining.Shared;

namespace CryBits.Contracts.Tests.Modules;

public interface IOrderedPart;

public sealed class AlphaPart : IOrderedPart;

public sealed class ZuluPart : IOrderedPart;

public interface IBrokenPart;

public sealed class BrokenPart : IBrokenPart
{
    public BrokenPart()
    {
        throw new InvalidOperationException("boom");
    }
}

public interface IStaticBrokenPart;

public sealed class StaticBrokenPart : IStaticBrokenPart
{
    static StaticBrokenPart()
    {
        throw new InvalidOperationException("static boom");
    }
}

public sealed class ModuleFolderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("crybits-module-folder");

    public void Dispose() => _folder.Delete(recursive: true);

    private DirectoryInfo Modules() => _folder.CreateSubdirectory(ModuleFolder.Name);

    private static string TestAssembly(string name) =>
        Path.Combine(Path.GetDirectoryName(typeof(ModuleFolderTests).Assembly.Location)!, name);

    [Fact]
    public void A_game_without_a_modules_folder_has_no_modules()
    {
        Assert.Empty(ModuleFolder.Load(_folder.FullName));
    }

    [Fact]
    public void Assemblies_load_in_file_name_order()
    {
        var modules = Modules();
        var first = TestAssembly("Microsoft.ApplicationInsights.dll");
        var second = TestAssembly("Microsoft.Bcl.AsyncInterfaces.dll");
        File.Copy(first, Path.Combine(modules.FullName, "a.dll"));
        File.Copy(second, Path.Combine(modules.FullName, "b.dll"));

        var loaded = ModuleFolder.Load(_folder.FullName);

        Assert.Equal(
            [AssemblyName.GetAssemblyName(first).Name, AssemblyName.GetAssemblyName(second).Name],
            loaded.Select(a => a.GetName().Name)
        );
    }

    [Fact]
    public void A_module_referencing_a_missing_side_is_left_unloaded()
    {
        File.Copy(
            Path.Combine(Path.GetDirectoryName(typeof(MiningShared).Assembly.Location)!, "Mining.Shared.dll"),
            Path.Combine(Modules().FullName, "Mining.Shared.dll")
        );

        var withoutSkip = ModuleFolder.Load(_folder.FullName);
        var withSkip = ModuleFolder.Load(_folder.FullName, "CryBits.Contracts");

        Assert.NotEmpty(withoutSkip);
        Assert.Empty(withSkip);
    }

    [Fact]
    public void A_skipped_assembly_is_reported()
    {
        File.Copy(
            Path.Combine(Path.GetDirectoryName(typeof(MiningShared).Assembly.Location)!, "Mining.Shared.dll"),
            Path.Combine(Modules().FullName, "Mining.Shared.dll")
        );
        var skipped = new List<string>();

        var loaded = ModuleFolder.Load(_folder.FullName, skipped.Add, "CryBits.Contracts");

        Assert.Empty(loaded);
        Assert.Equal(["Mining.Shared.dll"], skipped);
    }

    [Fact]
    public void A_modules_path_that_is_a_file_is_refused()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, ModuleFolder.Name), "not a folder");

        var error = Assert.Throws<ModuleException>(() => ModuleFolder.Load(_folder.FullName));

        Assert.Contains(ModuleFolder.Name, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unreadable_modules_folder_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var modules = Modules();
        File.Copy(
            Path.Combine(Path.GetDirectoryName(typeof(MiningShared).Assembly.Location)!, "Mining.Shared.dll"),
            Path.Combine(modules.FullName, "Mining.Shared.dll")
        );
        File.SetUnixFileMode(modules.FullName, UnixFileMode.None);
        try
        {
            var error = Assert.Throws<ModuleException>(() => ModuleFolder.Load(_folder.FullName));

            Assert.Contains(ModuleFolder.Name, error.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(
                modules.FullName,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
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
        var error = Assert.Throws<ModuleException>(() =>
            ModuleFolder.Create<IBrokenPart>([typeof(BrokenPart).Assembly]).ToList()
        );

        Assert.Contains("BrokenPart", error.Message, StringComparison.Ordinal);
        Assert.Contains("boom", error.Message, StringComparison.Ordinal);
        Assert.Contains("CryBits.Contracts.Tests", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_names_the_module_and_type_when_a_static_constructor_fails()
    {
        var error = Assert.Throws<ModuleException>(() =>
            ModuleFolder.Create<IStaticBrokenPart>([typeof(StaticBrokenPart).Assembly]).ToList()
        );

        Assert.Contains("StaticBrokenPart", error.Message, StringComparison.Ordinal);
        Assert.Contains("static boom", error.Message, StringComparison.Ordinal);
        Assert.Contains("CryBits.Contracts.Tests", error.Message, StringComparison.Ordinal);
    }
}
