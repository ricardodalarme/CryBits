using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Events;

namespace CryBits.Simulation.Tests.Events;

/// <summary>
/// Verifies that an event is immutable value data: it can be buffered, copied, and replayed without
/// aliasing shared state, and it carries no managed collection.
/// </summary>
public sealed class EventImmutabilityTests
{
    private const string EventsNamespace = "CryBits.Simulation.Contracts.Events";

    /// <summary>Every public event type is a readonly value type with only immutable state.</summary>
    [Fact]
    public void Every_event_is_immutable_value_data()
    {
        var eventTypes = typeof(EntitySpawnedEvent).Assembly.GetTypes()
            .Where(type => type.Namespace == EventsNamespace && type.IsValueType && !type.IsEnum)
            .ToArray();

        Assert.NotEmpty(eventTypes);

        foreach (var type in eventTypes)
        {
            Assert.True(
                type.IsDefined(typeof(IsReadOnlyAttribute), inherit: false),
                $"{type.Name} must be declared readonly.");

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.True(
                    property.SetMethod is null || IsInitOnly(property),
                    $"{type.Name}.{property.Name} must be get-only or init-only.");
            }

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.True(field.IsInitOnly, $"{type.Name}.{field.Name} must be readonly.");
                Assert.False(
                    IsManagedCollection(field.FieldType),
                    $"{type.Name}.{field.Name} must not be a managed collection.");
            }
        }
    }

    /// <summary>An event never carries a reference type or a delegate.</summary>
    [Fact]
    public void No_event_field_is_managed()
    {
        var eventTypes = typeof(EntitySpawnedEvent).Assembly.GetTypes()
            .Where(type => type.Namespace == EventsNamespace && type.IsValueType && !type.IsEnum);

        foreach (var type in eventTypes)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.True(
                    field.FieldType.IsValueType,
                    $"{type.Name}.{field.Name} must be an inline value type.");
            }
        }
    }

    /// <summary>An event with a nullable killer still holds only value data.</summary>
    [Fact]
    public void A_nullable_killer_is_still_value_data()
    {
        var unattributed = new EntityDiedEvent(new EntityHandle(1, 1), null, new Tick(1));
        var attributed = new EntityDiedEvent(new EntityHandle(1, 1), new EntityHandle(2, 1), new Tick(1));

        Assert.Null(unattributed.Killer);
        Assert.True(attributed.Killer.HasValue);
    }

    /// <summary>Chat text is stored inline, so an event stays free of managed references.</summary>
    [Fact]
    public void Chat_text_is_stored_inline()
    {
        var fact = new ChatMessageEvent(
            new EntityHandle(1, 1),
            ChatChannel.Local,
            FixedString256.From("inline"),
            new Tick(1));

        Assert.Equal(6, fact.Message.Length);
        Assert.Equal("inline", fact.Message.ToString());
    }

    private static bool IsManagedCollection(Type type) =>
        type != typeof(string)
        && (type.IsArray || typeof(IEnumerable).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type));

    /// <summary>
    /// A positional record struct exposes <c>init</c> accessors, which are not mutable state: the value
    /// cannot change after construction. An ordinary setter would be mutable state.
    /// </summary>
    /// <param name="property">The property to inspect.</param>
    /// <returns><see langword="true"/> when the setter is the compiler-generated <c>init</c> accessor.</returns>
    private static bool IsInitOnly(PropertyInfo property) =>
        property.SetMethod?.ReturnParameter
            .GetRequiredCustomModifiers()
            .Contains(typeof(IsExternalInit)) == true;
}
