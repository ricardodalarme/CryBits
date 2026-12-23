using System.Text.Json;
using CryBits.Client.Session;
using CryBits.Client;
using CryBits.Client.Replication;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests;

public sealed class ScreenFileTests
{
    public static TheoryData<string> Screens => ["Login", "Register", "Characters", "Hud"];

    [Theory]
    [MemberData(nameof(Screens))]
    public void The_default_screens_only_use_names_the_client_provides(string screen)
    {
        var world = new ReplicaWorld();
        var screens = new ClientScreens(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer(),
            () => ContentSnapshot.Empty);

        using var file = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "ui", "Screens", screen + ".gusj")));
        var unknown = new List<string>();
        var bound = 0;
        foreach (var variable in file.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray())
        {
            var name = variable.GetProperty("Name").GetString()!;
            var kind = name[(name.IndexOf('.') + 1)..];
            if (kind is "ValueName" or "ActionName" or "VisibleName" or "ListName")
            {
                bound++;
                var value = variable.GetProperty("ValueAsString").GetString()!;
                if (!screens.Bindings.Knows(kind, value))
                {
                    unknown.Add($"{name} = {value}");
                }
            }
        }

        Assert.Empty(unknown);
        Assert.NotEqual(0, bound);
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void The_default_screens_type_every_unit_as_a_gum_unit(string screen)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "ui", "Screens", screen + ".gusj")));

        // Gum throws while showing a screen whose unit variable is typed as a plain number.
        Assert.DoesNotContain(
            file.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray(),
            variable => variable.GetProperty("Name").GetString()!.EndsWith("Units", StringComparison.Ordinal)
                && variable.GetProperty("Type").GetString() == "int");
    }

    [Fact]
    public void The_register_screen_has_an_invite_code_box()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "ui", "Screens", "Register.gusj")));
        var instances = file.RootElement.GetProperty("Instances").EnumerateArray();

        Assert.Contains(instances, instance =>
            instance.GetProperty("Name").GetString() == "Invite"
            && instance.GetProperty("BaseType").GetString() == "Controls/TextBox");
    }
}
