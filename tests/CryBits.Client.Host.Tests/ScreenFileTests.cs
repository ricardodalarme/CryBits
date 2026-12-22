using System.Text.Json;
using CryBits.Client.Composition.Session;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Replication;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;

namespace CryBits.Client.Host.Tests;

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
}
