using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies the durable records are closed, immutable value shapes.</summary>
public sealed class DurableModelTests
{
    /// <summary>Every durable record type is sealed so no mutable subclass can exist.</summary>
    /// <param name="type">The durable record type.</param>
    [Theory]
    [InlineData(typeof(AccountRecord))]
    [InlineData(typeof(CharacterRecord))]
    [InlineData(typeof(CharacterState))]
    [InlineData(typeof(PartyRecord))]
    [InlineData(typeof(ContentRevisionRecord))]
    [InlineData(typeof(OutboxMessage))]
    [InlineData(typeof(InventorySlotState))]
    [InlineData(typeof(EquipmentSlotState))]
    [InlineData(typeof(HotbarSlotState))]
    public void Durable_types_are_sealed(Type type)
    {
        Assert.True(type.IsSealed);
    }

    /// <summary>Every durable type exposes setters as init-only, never as public setters.</summary>
    /// <param name="type">The durable record type.</param>
    [Theory]
    [InlineData(typeof(AccountRecord))]
    [InlineData(typeof(CharacterRecord))]
    [InlineData(typeof(CharacterState))]
    [InlineData(typeof(PartyRecord))]
    [InlineData(typeof(ContentRevisionRecord))]
    [InlineData(typeof(OutboxMessage))]
    [InlineData(typeof(InventorySlotState))]
    [InlineData(typeof(EquipmentSlotState))]
    [InlineData(typeof(HotbarSlotState))]
    public void Properties_are_init_only(Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var setter = property.SetMethod;
            if (setter is null)
            {
                continue;
            }

            Assert.Contains(
                typeof(IsExternalInit),
                setter.ReturnParameter.GetRequiredCustomModifiers());
        }

        Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance));
    }
}
