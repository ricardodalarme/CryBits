using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Gameplay.Shared.Tests.Commands;

/// <summary>
/// Verifies that a command is immutable value data: no settable member and no managed collection, so a
/// command can be copied, buffered, and replayed without aliasing shared state.
/// </summary>
public sealed class CommandImmutabilityTests
{
    /// <summary>Every public command type is a readonly value type with only immutable state.</summary>
    [Fact]
    public void Every_command_is_immutable_value_data()
    {
        var commandTypes = CommandTypes();
        Assert.NotEmpty(commandTypes);

        foreach (var type in commandTypes)
        {
            Assert.True(
                type.IsDefined(typeof(IsReadOnlyAttribute), inherit: false),
                $"{type.Name} must be declared readonly."
            );

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.False(property.CanWrite, $"{type.Name}.{property.Name} must be get-only.");
            }

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.True(field.IsInitOnly, $"{type.Name}.{field.Name} must be readonly.");
                Assert.False(
                    IsManagedCollection(field.FieldType),
                    $"{type.Name}.{field.Name} must not be a managed collection."
                );
            }
        }
    }

    /// <summary>A command never carries a reference type or a delegate.</summary>
    [Fact]
    public void No_command_field_is_managed()
    {
        foreach (var type in CommandTypes())
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.True(
                    field.FieldType.IsValueType,
                    $"{type.Name}.{field.Name} must be an unmanaged or inline value type."
                );
            }
        }
    }

    /// <summary>
    /// A command is reference-free, including in its nested values, so it can live in a pooled ring
    /// buffer with no GC tracking and can be copied by value without aliasing.
    /// </summary>
    [Fact]
    public void No_command_type_contains_references()
    {
        foreach (var type in CommandTypes())
        {
            Assert.False(
                ContainsReferences(type),
                $"{type.Name} must not contain a reference; commands are copied and buffered by value."
            );
        }
    }

    /// <summary>
    /// No command declares serialization metadata. Encoding belongs to the protocol package, so a
    /// contract type that carries a serializer attribute has crossed the boundary.
    /// </summary>
    [Fact]
    public void No_command_type_declares_serialization_attributes()
    {
        foreach (var type in CommandTypes())
        {
            AssertNoSerializationAttribute(type);

            foreach (
                var member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            )
            {
                AssertNoSerializationAttribute(member);
            }
        }
    }

    private static Type[] CommandTypes() =>
        [
            .. new[] { typeof(MoveCommand).Assembly, typeof(RpgShared).Assembly }
                .SelectMany(assembly => assembly.GetTypes())
                .Where(type =>
                    type.IsPublic
                    && type.Name.EndsWith("Command", StringComparison.Ordinal)
                    && type.IsValueType
                    && !type.IsEnum
                ),
        ];

    private static bool ContainsReferences(Type type) =>
        (bool)
            typeof(RuntimeHelpers)
                .GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!
                .MakeGenericMethod(type)
                .Invoke(null, null)!;

    private static void AssertNoSerializationAttribute(MemberInfo member)
    {
        foreach (var attribute in member.GetCustomAttributes(inherit: false))
        {
            Assert.False(
                IsSerializationAttribute(attribute),
                $"{member.DeclaringType?.Name}.{member.Name} must not carry {attribute.GetType().Name}."
            );
        }
    }

    private static bool IsSerializationAttribute(object attribute)
    {
        var attributeType = attribute.GetType();
        var ns = attributeType.Namespace ?? string.Empty;

        if (
            ns.StartsWith("System.Runtime.Serialization", StringComparison.Ordinal)
            || ns.StartsWith("System.Text.Json", StringComparison.Ordinal)
            || ns.StartsWith("Newtonsoft", StringComparison.Ordinal)
            || ns.StartsWith("MemoryPack", StringComparison.Ordinal)
            || ns.StartsWith("MessagePack", StringComparison.Ordinal)
        )
        {
            return true;
        }

        var name = attributeType.Name;
        return name.Contains("Serialize", StringComparison.Ordinal)
            || name.Contains("Json", StringComparison.Ordinal)
            || name.Contains("DataContract", StringComparison.Ordinal)
            || name.Contains("DataMember", StringComparison.Ordinal)
            || name.Contains("KnownType", StringComparison.Ordinal);
    }

    private static bool IsManagedCollection(Type type) =>
        type != typeof(string)
        && (type.IsArray || typeof(IEnumerable).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type));
}
