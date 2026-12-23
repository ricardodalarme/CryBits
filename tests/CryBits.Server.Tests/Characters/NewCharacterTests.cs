using CryBits.Networking.Messages;
using CryBits.Server.Characters;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Characters;

/// <summary>Verifies that character creation only accepts looks the chosen class offers.</summary>
public sealed class NewCharacterTests
{
    [Fact]
    public void An_offered_look_is_stored_in_the_create_request()
    {
        var content = OnlineServerHarness.BuildContent();

        var error = NewCharacter.TryCreate(
            content,
            TestData.ClassId.Value,
            "Aria",
            OnlineServerHarness.SecondLookId,
            out var request);

        Assert.Equal(AccountError.None, error);
        Assert.NotNull(request);
        Assert.Equal(OnlineServerHarness.SecondLookId, request!.LookId);
        Assert.Equal(TestData.ClassId, request.ClassId);
    }

    [Fact]
    public void A_look_the_class_does_not_offer_is_refused()
    {
        var content = OnlineServerHarness.BuildContent();
        var notOffered = Guid.Parse("c1000000-0000-4000-8000-000000000099");

        var error = NewCharacter.TryCreate(
            content,
            TestData.ClassId.Value,
            "Aria",
            notOffered,
            out var request);

        Assert.Equal(AccountError.UnknownLook, error);
        Assert.Null(request);
    }

    [Fact]
    public void An_empty_look_takes_the_class_first_offered_look()
    {
        var content = OnlineServerHarness.BuildContent();

        var error = NewCharacter.TryCreate(
            content,
            TestData.ClassId.Value,
            "Aria",
            Guid.Empty,
            out var request);

        Assert.Equal(AccountError.None, error);
        Assert.NotNull(request);
        Assert.Equal(OnlineServerHarness.FirstLookId, request!.LookId);
    }

    [Fact]
    public void A_class_without_looks_keeps_the_fallback_sprite()
    {
        var content = OnlineServerHarness.BuildContent();
        var classWithoutLooks = content.Definitions.Classes.All[0] with { Looks = [] };
        var definitions = content.Definitions;
        var snapshot = content.WithDefinitions(
            new CryBits.Content.Catalogs.DefinitionSet(
                new CryBits.Content.Catalogs.DefinitionCatalog<CryBits.Content.Definitions.ClassDefinition>(
                    [classWithoutLooks]),
                definitions.Items,
                definitions.Npcs,
                definitions.Shops,
                definitions.Tilesets));

        var error = NewCharacter.TryCreate(snapshot, TestData.ClassId.Value, "Aria", Guid.Empty, out var request);

        Assert.Equal(AccountError.None, error);
        Assert.NotNull(request);
        Assert.Equal(Guid.Empty, request!.LookId);
    }
}
