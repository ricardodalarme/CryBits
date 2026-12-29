using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Content.Serialization;

namespace CryBits.Content.Tests.Format;

// The record is the format, so these fill every field of every record with something a new one would not
// hold, and expect all of it back. A field the format cannot carry fails here without a new test.
public sealed class ContentJsonTests
{
    private const int Depth = 4;

    public static TheoryData<Type> Records()
    {
        var data = new TheoryData<Type>();
        foreach (
            var type in typeof(ItemDefinition)
                .Assembly.GetTypes()
                .Where(type => !type.IsAbstract && IsRecordOfContent(type))
                .OrderBy(type => type.Name, StringComparer.Ordinal)
        )
        {
            data.Add(type);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Records))]
    public void EveryFieldSurvivesAWriteAndARead(Type type)
    {
        var written = Filled(type, Depth)!;
        var declared = Family(type) ?? type;
        var options = ContentJson.Options();

        var json = JsonSerializer.SerializeToUtf8Bytes(written, declared, options);
        var read = JsonSerializer.Deserialize(json, declared, options)!;

        AssertSame(written, read, type.Name);
    }

    [Fact]
    public void AFieldAtItsDefaultIsNotWritten()
    {
        var json = JsonSerializer.Serialize<Effect>(new HealEffect(5), ContentJson.Options());

        Assert.Equal( /*lang=json,strict*/
            """{"type":"heal","amount":5}""",
            json
        );
    }

    // Each of these would otherwise load as something the writer did not say: a free item, a status with no
    // name, an NPC with no health.
    [Theory]
    [InlineData(
        typeof(ShopItem), /*lang=json,strict*/
        """{"item":"00000000-0000-4000-8000-000000000001","sellPrice":1}"""
    )]
    [InlineData(
        typeof(StatBlock), /*lang=json,strict*/
        """{"strength":1}"""
    )]
    [InlineData(
        typeof(Effect), /*lang=json,strict*/
        """{"type":"change_vital","amount":5}"""
    )]
    [InlineData(
        typeof(Condition), /*lang=json,strict*/
        """{"type":"has_item"}"""
    )]
    public void AFieldWithoutADefaultMustBeWritten(Type type, string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, type, ContentJson.Options()));

    [Fact]
    public void AValueThatMayBeNullMayBeLeftOut()
    {
        var options = ContentJson.Options(ContentVocabulary.BuiltIn.Register<ShoutEffect>("test.shout"));

        var json = JsonSerializer.Serialize<Effect>(new ShoutEffect(null), options);

        Assert.Equal(new ShoutEffect(null), JsonSerializer.Deserialize<Effect>(json, options));
    }

    private sealed record ShoutEffect(string? Words) : Effect
    {
        public override string Type => "test.shout";
    }

    [Fact]
    public void HideHidesUnlessItSaysOtherwise()
    {
        var command = (HideNpcCommand)
            JsonSerializer.Deserialize<EventCommand>(
                """{"do":"hide","npc":"00000000-0000-4000-8000-000000000001"}""",
                ContentJson.Options()
            )!;

        Assert.True(command.Hidden);
    }

    [Fact]
    public void AnEmptyOptionalTextIsNoText()
    {
        var npc = JsonSerializer.Deserialize<NpcDefinition>(
            JsonSerializer.Serialize(
                new
                {
                    dialogue = "",
                    id = Guid.NewGuid(),
                    name = "npc",
                    sprite = Guid.NewGuid(),
                    behavior = "idle",
                    stats = new
                    {
                        strength = 0,
                        endurance = 0,
                        intelligence = 0,
                        agility = 0,
                        will = 0,
                    },
                    vitals = new
                    {
                        hp = 1,
                        mp = 0,
                        maxHp = 1,
                        maxMp = 0,
                    },
                    aggroRangeTiles = 0,
                    movementSpeed = 1,
                    respawnSeconds = 1,
                }
            ),
            ContentJson.Options()
        )!;

        Assert.Null(npc.Dialogue);
    }

    [Fact]
    public void AnUnknownFieldIsAnError()
    {
        var error = Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<Effect>("""{"type":"heal","amout":5}""", ContentJson.Options())
        );

        Assert.Contains("amout", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AListThatIsNotWrittenReadsAsAnEmptyList()
    {
        var command = Assert.IsType<IfCommand>(
            JsonSerializer.Deserialize<EventCommand>("""{"do":"if"}""", ContentJson.Options())
        );

        Assert.Empty(command.Conditions);
        Assert.Empty(command.Then);
        Assert.Empty(command.Else);
    }

    [Theory]
    [InlineData( /*lang=json,strict*/
        """{"do":"repeat","commands":[null]}"""
    )]
    [InlineData( /*lang=json,strict*/
        """{"do":"say","text":null}"""
    )]
    [InlineData( /*lang=json,strict*/
        """{"do":"walk","direction":"up, down"}"""
    )]
    [InlineData( /*lang=json,strict*/
        """{"do":"walk","direction":1}"""
    )]
    public void WhatTheOldFormatCouldNotSayIsRefused(string json)
    {
        var error = Assert.ThrowsAny<Exception>(() =>
            JsonSerializer.Deserialize<EventCommand>(json, ContentJson.Options())
        );

        Assert.True(error is JsonException or ArgumentException or InvalidOperationException, error.ToString());
    }

    // Every list of things in a record refuses a null entry, so nothing after the reader has to look for one.
    [Theory]
    [MemberData(nameof(Records))]
    public void NoListTakesANullEntry(Type type)
    {
        var record = Filled(type, depth: 1)!;
        foreach (
            var property in Fields(type)
                .Where(property =>
                    property.PropertyType is { IsGenericType: true } list
                    && list.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
                    && !list.GetGenericArguments()[0].IsValueType
                )
        )
        {
            var nulls = Array.CreateInstance(property.PropertyType.GetGenericArguments()[0], 1);
            var withNull = typeof(ImmutableArray)
                .GetMethods()
                .Single(method =>
                    method.Name == nameof(ImmutableArray.ToImmutableArray)
                    && method.GetParameters() is [{ ParameterType.Name: "IEnumerable`1" }]
                )
                .MakeGenericMethod(property.PropertyType.GetGenericArguments()[0])
                .Invoke(null, [nulls])!;

            var error = Assert.Throws<TargetInvocationException>(() => property.SetValue(record, withNull));

            Assert.IsType<ArgumentException>(error.InnerException);
        }
    }

    private static bool IsRecordOfContent(Type type) =>
        Family(type) is not null
        || type.BaseType is { IsGenericType: true } parent && parent.GetGenericTypeDefinition() == typeof(Definition<>);

    private static Type? Family(Type type) =>
        typeof(Effect).IsAssignableFrom(type) ? typeof(Effect)
        : typeof(Condition).IsAssignableFrom(type) ? typeof(Condition)
        : typeof(EventCommand).IsAssignableFrom(type) ? typeof(EventCommand)
        : typeof(CutsceneStep).IsAssignableFrom(type) ? typeof(CutsceneStep)
        : null;

    private static object? Filled(Type type, int depth)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            return Filled(inner, depth);
        }

        if (type == typeof(string))
        {
            return "word";
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type.IsPrimitive)
        {
            return Convert.ChangeType(3, type, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (type == typeof(Guid))
        {
            return new Guid("11111111-2222-4333-8444-555555555555");
        }

        if (type == typeof(LocalizationKey))
        {
            return new LocalizationKey("some.key");
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).Cast<object>().Last();
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            var element = type.GetGenericArguments()[0];
            var list = Array.CreateInstance(element, depth > 0 ? 1 : 0);
            if (depth > 0)
            {
                list.SetValue(Filled(Concrete(element), depth - 1), 0);
            }

            return typeof(ImmutableArray)
                .GetMethods()
                .Single(method =>
                    method.Name == nameof(ImmutableArray.ToImmutableArray)
                    && method.GetParameters() is [{ ParameterType.Name: "IEnumerable`1" }]
                )
                .MakeGenericMethod(element)
                .Invoke(null, [list]);
        }

        if (type.IsAbstract)
        {
            return Filled(Concrete(type), depth);
        }

        var constructor = type.GetConstructors().MaxBy(found => found.GetParameters().Length);
        var record = constructor is null
            ? Activator.CreateInstance(type)
            : constructor.Invoke([
                .. constructor.GetParameters().Select(parameter => Filled(parameter.ParameterType, depth - 1)),
            ]);
        foreach (var property in Fields(type))
        {
            if (depth <= 0 && Family(property.PropertyType) is not null)
            {
                continue;
            }

            // A look layer's order names each of the four directions once.
            property.SetValue(
                record,
                property.Name == "DirectionOrder"
                    ? ImmutableArray.Create(3, 2, 1, 0)
                    : Filled(property.PropertyType, depth - 1)
            );
        }

        return record;
    }

    // A leaf of each family, so filling never goes round in circles.
    private static Type Concrete(Type type) =>
        type == typeof(Effect) ? typeof(HealEffect)
        : type == typeof(Condition) ? typeof(LevelCondition)
        : type == typeof(EventCommand) ? typeof(SayCommand)
        : type == typeof(CutsceneStep) ? typeof(TitleStep)
        : type;

    private static IEnumerable<PropertyInfo> Fields(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0);

    private static void AssertSame(object? expected, object? actual, string path)
    {
        if (expected is null || actual is null)
        {
            Assert.True(expected is null && actual is null, $"{path}: {expected ?? "null"} became {actual ?? "null"}");
            return;
        }

        Assert.True(
            expected.GetType() == actual.GetType(),
            $"{path}: {expected.GetType().Name} became {actual.GetType().Name}"
        );
        var type = expected.GetType();
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(Guid))
        {
            Assert.True(expected.Equals(actual), $"{path}: {expected} became {actual}");
        }
        else if (expected is IEnumerable list)
        {
            object?[] before = [.. list.Cast<object?>()];
            object?[] after = [.. ((IEnumerable)actual).Cast<object?>()];
            Assert.True(before.Length == after.Length, $"{path}: {before.Length} entries became {after.Length}");
            for (var i = 0; i < before.Length; i++)
            {
                AssertSame(before[i], after[i], $"{path}[{i}]");
            }
        }
        else
        {
            foreach (
                var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(property => property.GetIndexParameters().Length == 0)
            )
            {
                AssertSame(property.GetValue(expected), property.GetValue(actual), $"{path}.{property.Name}");
            }
        }
    }
}
