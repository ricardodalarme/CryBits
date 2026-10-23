using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using CryBits.Simulation.Contracts.Commands;

namespace CryBits.Simulation.Tests.Commands;

/// <summary>
/// Verifies that a command is immutable value data: no settable member and no managed collection, so a
/// command can be copied, buffered, and replayed without aliasing shared state.
/// </summary>
public sealed class CommandImmutabilityTests
{
    private const string CommandsNamespace = "CryBits.Simulation.Contracts.Commands";

    /// <summary>Every public command type is a readonly value type with only immutable state.</summary>
    [Fact]
    public void Every_command_is_immutable_value_data()
    {
        var commandTypes = typeof(MoveCommand).Assembly.GetTypes()
            .Where(type => type.Namespace == CommandsNamespace && type.IsValueType && !type.IsEnum)
            .ToArray();

        Assert.NotEmpty(commandTypes);

        foreach (var type in commandTypes)
        {
            Assert.True(
                type.IsDefined(typeof(IsReadOnlyAttribute), inherit: false),
                $"{type.Name} must be declared readonly.");

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.False(property.CanWrite, $"{type.Name}.{property.Name} must be get-only.");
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

    /// <summary>A command never carries a reference type or a delegate.</summary>
    [Fact]
    public void No_command_field_is_managed()
    {
        var commandTypes = typeof(MoveCommand).Assembly.GetTypes()
            .Where(type => type.Namespace == CommandsNamespace && type.IsValueType && !type.IsEnum);

        foreach (var type in commandTypes)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.True(
                    field.FieldType.IsValueType,
                    $"{type.Name}.{field.Name} must be an unmanaged or inline value type.");
            }
        }
    }

    private static bool IsManagedCollection(Type type) =>
        type != typeof(string)
        && (type.IsArray || typeof(IEnumerable).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type));
}
