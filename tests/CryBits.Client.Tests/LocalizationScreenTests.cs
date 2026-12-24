using CryBits.Client;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Quests;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CryBits.Client.Tests;

/// <summary>Client screen texts resolve through content localization in every shipped locale.</summary>
public sealed class LocalizationScreenTests
{
    // Every file of the screens, so a new window is covered without being listed.
    private static string[] CoveredScreenFiles()
    {
        string client = Path.Combine(RepositoryRoot(), "src", "CryBits.Client");
        return
        [
            .. Directory.GetFiles(Path.Combine(client, "Screens"), "*.cs", SearchOption.AllDirectories),
        ];
    }

    [Fact]
    public void Every_ui_key_referenced_by_client_screens_exists_in_both_sample_locales()
    {
        LocalizationCatalog en = Catalog("en");
        LocalizationCatalog pt = Catalog("pt-BR");
        SortedSet<string> keys = ReferencedUiKeys();

        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.True(en.Contains(new LocalizationKey(key)), $"en is missing {key}"));
        Assert.All(keys, key => Assert.True(pt.Contains(new LocalizationKey(key)), $"pt-BR is missing {key}"));
    }

    [Fact]
    public void Sample_locales_have_the_same_keys_placeholders_and_no_empty_text()
    {
        LocalizationCatalog en = Catalog("en");
        LocalizationCatalog pt = Catalog("pt-BR");
        LocalizationKey[] enKeys = [.. en.SortedKeys];
        LocalizationKey[] ptKeys = [.. pt.SortedKeys];

        Assert.Equal(enKeys, ptKeys);
        foreach (LocalizationKey key in enKeys)
        {
            string english = en.Get(key);
            string portuguese = pt.Get(key);
            Assert.False(string.IsNullOrWhiteSpace(english), $"en/{key.Value} is blank");
            Assert.False(string.IsNullOrWhiteSpace(portuguese), $"pt-BR/{key.Value} is blank");
            Assert.Equal(Placeholders(english), Placeholders(portuguese));
        }
    }

    [Fact]
    public void Missing_keys_fall_back_to_safe_english_text()
    {
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer { Name = "Hero" },
            () => ContentSnapshot.Empty);

        screens.Get<MenusWindow>().Credentials = () => (string.Empty, string.Empty);
        screens.Bindings.Actions["client.login"]();
        Assert.Equal("Type your user name and password.", screens.Bindings.Values["client.status"]());

        screens.Get<MenusWindow>().Credentials = () => ("ab", "short");
        screens.Get<MenusWindow>().ConfirmPassword = () => "short";
        screens.Bindings.Actions["client.register"]();
        Assert.Equal(
            "The user name needs 3 or more letters, digits or underscores.",
            screens.Get<MenusWindow>().Status);

        Assert.Equal("0 gold", screens.Bindings.Values["player.gold"]());
        Assert.Equal("Health", screens.Bindings.Values["player.health"]());
        Assert.Equal("No quests yet.", screens.Get<QuestsWindow>().QuestLogText());
        Assert.Equal("Too far away.", Refusals.Refusal(CommandRejectionReason.OutOfRangeTarget));
        Assert.Equal("CryBits", screens.Bindings.Values["screen.login.title"]());
        Assert.Equal("Inventory (I)", screens.Bindings.Values["hud.inventory_button"]());
        Assert.Equal("missing.key", screens.Context.Texts.Text(new LocalizationKey("missing.key")));
    }

    [Fact]
    public void Portuguese_catalog_changes_screen_text_when_it_is_the_active_locale()
    {
        LocalizationSet both = SampleLocalization();
        Assert.Equal("Settings", both.Get(new LocalizationKey("ui.settings.title")));
        Assert.Equal("Opções", both.Get(new LocalizationKey("ui.settings.title"), "pt-BR"));
        Assert.Equal("Gold", both.Get(new LocalizationKey("item.gold.name")));
        Assert.Equal("Ouro", both.Get(new LocalizationKey("item.gold.name"), "pt-BR"));
        Assert.Equal("No quests yet.", both.Get(new LocalizationKey("ui.quest.none")));
        Assert.Equal("Nenhuma missão ainda.", both.Get(new LocalizationKey("ui.quest.none"), "pt-BR"));

        ContentSnapshot baseContent = ClientContentFixture.ItemSnapshot();
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            baseContent.Definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            SampleLocalization(fallback: "pt-BR"));
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer { Name = "Herói" },
            () => content);

        Assert.Equal("Ouro", screens.Context.Texts.Text(new LocalizationKey("item.gold.name")));
        Assert.Equal("0 ouro", screens.Bindings.Values["player.gold"]());
        Assert.Equal("Vida", screens.Bindings.Values["player.health"]());
        Assert.Equal("Mochila", screens.Bindings.Values["hud.inventory_title"]());
        Assert.Equal("Entrar", screens.Bindings.Values["screen.login.login"]());
        Assert.Equal("Classe", screens.Bindings.Values["screen.characters.class"]());
        Assert.Contains("E falar", screens.Bindings.Values["hud.help"](), StringComparison.Ordinal);
        Assert.Equal("Nenhuma missão ainda.", screens.Get<QuestsWindow>().QuestLogText());
    }

    [Fact]
    public void Covered_screen_files_route_user_facing_text_through_localization()
    {
        string root = RepositoryRoot();
        string[] patterns =
        [
            @"Status\s*=\s*""[A-Za-z]",
            @"Log\(\$""",
            @"Announce\(\$""",
            @"Log\(""[A-Za-z]",
            @"Announce\(""[A-Za-z]",
            @"Message\s*=\s*\$""",
            @"Pending\s*=\s*""[A-Za-z]",
        ];

        foreach (string file in CoveredScreenFiles())
        {
            string text = File.ReadAllText(file);
            foreach (string pattern in patterns)
            {
                Assert.False(
                    Regex.IsMatch(text, pattern),
                    $"{file} contains raw user-facing text matching {pattern}");
            }
        }
    }

    [Fact]
    public void Sample_screen_labels_bind_to_known_non_empty_values()
    {
        ContentSnapshot baseContent = ClientContentFixture.ItemSnapshot();
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            baseContent.Definitions,
            baseContent.Maps,
            baseContent.Assets,
            baseContent.Rules,
            SampleLocalization());
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer { Name = "Hero" },
            () => content);

        foreach (string screen in new[] { "Login", "Register", "Recover", "Characters", "Account", "Hud" })
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(SampleRoot(), "ui", "Screens", screen + ".gusj")));
            foreach (JsonElement variable in document.RootElement
                .GetProperty("States")[0]
                .GetProperty("Variables")
                .EnumerateArray())
            {
                string name = variable.GetProperty("Name").GetString()!;
                if (!name.EndsWith(".ValueName", StringComparison.Ordinal))
                {
                    continue;
                }

                string value = variable.GetProperty("ValueAsString").GetString()!;
                Assert.True(screens.Bindings.Knows("ValueName", value), $"{screen}.{name} = {value}");
                if (value.StartsWith("screen.", StringComparison.Ordinal)
                    || value.StartsWith("hud.", StringComparison.Ordinal))
                {
                    Assert.False(
                        string.IsNullOrWhiteSpace(screens.Bindings.Values[value]()),
                        $"{screen}.{name} = {value} is empty");
                }
            }
        }
    }

    private static SortedSet<string> ReferencedUiKeys()
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in CoveredScreenFiles())
        {
            string text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(text, "\"(ui\\.[A-Za-z0-9_.]+)\""))
            {
                keys.Add(match.Groups[1].Value);
            }
        }

        foreach (string prefix in keys.Where(static key => key.EndsWith('.')).ToArray())
        {
            keys.Remove(prefix);
        }

        foreach (InputAction action in InputActions.All)
        {
            keys.Add("ui.input." + action);
        }

        foreach (string attribute in Enum.GetNames<AttributeKind>())
        {
            keys.Add("ui.attribute." + attribute);
        }

        foreach (string slot in Enum.GetNames<EquipmentSlot>())
        {
            keys.Add("ui.equipment.slot." + slot);
        }

        foreach (string vital in Enum.GetNames<VitalKind>())
        {
            keys.Add("ui.vital." + vital);
        }

        foreach (string badge in new[] { "Wpn", "Armor", "Helm", "Shld", "Boot", "Acc" })
        {
            keys.Add("ui.equipment.badge." + badge);
        }

        return keys;
    }

    private static string[] Placeholders(string text) =>
        [.. Regex.Matches(text, @"\{(\d+)(?:[^}]*)\}").Select(static match => match.Groups[1].Value).Order()];

    private static LocalizationSet SampleLocalization(string fallback = "en") =>
        new(
            ImmutableDictionary<string, LocalizationCatalog>.Empty
                .Add("en", Catalog("en"))
                .Add("pt-BR", Catalog("pt-BR")),
            fallback);

    private static LocalizationCatalog Catalog(string locale)
    {
        string path = Path.Combine(SampleRoot(), "localization", locale + ".json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        var entries = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();
        foreach (JsonProperty property in document.RootElement.GetProperty("entries").EnumerateObject())
        {
            entries.Add(new LocalizationKey(property.Name), property.Value.GetString()!);
        }

        return new LocalizationCatalog(locale, entries.ToImmutable());
    }

    private static string SampleRoot() => Path.Combine(RepositoryRoot(), "samples", "StarterGame");

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "CryBits.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("CryBits.slnx was not found above the test output.");
    }
}
