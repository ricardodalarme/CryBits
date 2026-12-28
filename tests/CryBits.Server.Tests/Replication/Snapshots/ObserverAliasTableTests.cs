using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Snapshots;

namespace CryBits.Server.Tests.Replication.Snapshots;

/// <summary>
/// Verifies monotonic alias issuance, retirement without reuse, live-collision rejection, the
/// lifetime capacity budget, and the unknown-alias protocol error.
/// </summary>
public sealed class ObserverAliasTableTests
{
    private static EntityKey Key(byte value) => new(new Guid((uint)(0x1000 + value), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>An empty table issues ascending ids from zero.</summary>
    [Fact]
    public void Assignment_issues_fresh_ascending_aliases()
    {
        var table = new ObserverAliasTable(4);

        var first = table.Assign(new EntityHandle(3, 1), Key(3));
        var second = table.Assign(new EntityHandle(7, 1), Key(7));
        var third = table.Assign(new EntityHandle(9, 1), Key(9));

        Assert.Equal(new WireEntityId(1), first);
        Assert.Equal(new WireEntityId(2), second);
        Assert.Equal(new WireEntityId(3), third);
        Assert.Equal(3, table.Count);
        Assert.Equal(3, table.Issued);
        Assert.Equal(1, table.Remaining);
        Assert.Equal([first, second, third], table.LiveAliases);
    }

    /// <summary>Assigning the same handle twice is idempotent and does not consume a second alias.</summary>
    [Fact]
    public void Assigning_the_same_handle_is_idempotent()
    {
        var table = new ObserverAliasTable(4);
        var handle = new EntityHandle(2, 1);
        var key = Key(2);

        var first = table.Assign(handle, key);
        var second = table.Assign(handle, key);

        Assert.Equal(first, second);
        Assert.Equal(1, table.Count);
        Assert.Equal(1, table.Issued);
        Assert.Equal(3, table.Remaining);
    }

    /// <summary>A released alias is retired forever; the next entity receives a fresh value.</summary>
    [Fact]
    public void A_released_alias_is_never_reassigned()
    {
        var table = new ObserverAliasTable(4);
        var first = table.Assign(new EntityHandle(0, 1), Key(0));
        var second = table.Assign(new EntityHandle(1, 1), Key(1));
        _ = table.Assign(new EntityHandle(2, 1), Key(2));

        Assert.True(table.Release(new EntityHandle(1, 1)));
        Assert.False(table.TryResolve(second, out _));
        Assert.Equal(2, table.Count);
        Assert.Equal(3, table.Issued);
        Assert.Equal(1, table.Remaining);

        var replacement = table.Assign(new EntityHandle(5, 1), Key(5));

        Assert.NotEqual(second, replacement);
        Assert.NotEqual(first, replacement);
        Assert.Equal(new WireEntityId(4), replacement);
        Assert.Equal(4, table.Issued);
        Assert.Equal(0, table.Remaining);
    }

    /// <summary>A bound alias is never handed to a second live entity.</summary>
    [Fact]
    public void A_live_alias_is_never_reused()
    {
        var table = new ObserverAliasTable(1);
        var first = table.Assign(new EntityHandle(0, 1), Key(0));

        Assert.False(table.TryAssign(new EntityHandle(1, 1), Key(1), out var rejected));
        Assert.Equal(WireEntityId.None, rejected);
        Assert.Equal(new WireEntityId(1), first);
        Assert.Equal(first, table.Assign(new EntityHandle(0, 1), Key(0)));
    }

    /// <summary>A durable key bound to a live handle cannot be handed to another handle.</summary>
    [Fact]
    public void A_duplicate_live_key_is_rejected()
    {
        var table = new ObserverAliasTable(4);
        var key = Key(1);
        _ = table.Assign(new EntityHandle(0, 1), key);

        var exception = Assert.Throws<AliasCollisionException>(() => table.Assign(new EntityHandle(1, 1), key));

        Assert.Contains("already bound", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, table.Count);
    }

    /// <summary>A recycled handle cannot silently rebind its alias to a different entity key.</summary>
    [Fact]
    public void Rebinding_a_handle_to_another_key_is_rejected()
    {
        var table = new ObserverAliasTable(4);
        var handle = new EntityHandle(4, 1);
        _ = table.Assign(handle, Key(4));

        _ = Assert.Throws<AliasCollisionException>(() => table.Assign(handle, Key(9)));
        Assert.Equal(1, table.Count);
    }

    /// <summary>The lifetime budget is not replenished by releasing bindings.</summary>
    [Fact]
    public void Capacity_exhaustion_is_permanent()
    {
        var table = new ObserverAliasTable(2);
        _ = table.Assign(new EntityHandle(0, 1), Key(0));
        _ = table.Assign(new EntityHandle(1, 1), Key(1));

        Assert.Equal(0, table.Remaining);
        Assert.False(table.TryAssign(new EntityHandle(2, 1), Key(2), out _));

        var exception = Assert.Throws<AliasCapacityExceededException>(() =>
            table.Assign(new EntityHandle(2, 1), Key(2))
        );
        Assert.Equal(2, exception.Capacity);

        Assert.True(table.Release(new EntityHandle(1, 1)));
        Assert.Equal(0, table.Remaining);
        Assert.False(table.TryAssign(new EntityHandle(2, 1), Key(2), out _));
    }

    /// <summary>An unknown alias is a protocol error carrying the structured code.</summary>
    [Fact]
    public void An_unknown_alias_is_a_protocol_error()
    {
        var table = new ObserverAliasTable(4);

        var exception = Assert.Throws<UnknownAliasException>(() => table.Resolve(new WireEntityId(4)));

        Assert.Equal(SnapshotErrorCode.UnknownAlias, exception.ErrorCode);
        Assert.Equal(new WireEntityId(4), exception.Alias);
        Assert.False(table.TryResolve(new WireEntityId(4), out var handle));
        Assert.True(handle.IsNone);
    }

    /// <summary>Releasing an unknown handle or alias reports that nothing was released.</summary>
    [Fact]
    public void Releasing_an_unknown_binding_reports_false()
    {
        var table = new ObserverAliasTable(4);

        Assert.False(table.Release(new EntityHandle(1, 1)));
        Assert.False(table.Release(new WireEntityId(2)));
    }

    /// <summary>Clear drops every binding without recycling an issued alias.</summary>
    [Fact]
    public void Clear_drops_every_binding_without_recycling()
    {
        var table = new ObserverAliasTable(4);
        _ = table.Assign(new EntityHandle(0, 1), Key(0));
        _ = table.Assign(new EntityHandle(1, 1), Key(1));

        table.Clear();

        Assert.Equal(0, table.Count);
        Assert.Empty(table.LiveAliases);
        Assert.Equal(2, table.Issued);
        Assert.Equal(new WireEntityId(3), table.Assign(new EntityHandle(9, 2), Key(9)));
    }

    /// <summary>A binding exposes both identities.</summary>
    [Fact]
    public void A_binding_resolves_handle_and_key()
    {
        var table = new ObserverAliasTable(4);
        var handle = new EntityHandle(2, 3);
        var key = Key(2);
        var alias = table.Assign(handle, key);

        Assert.True(table.TryResolve(alias, out var resolvedHandle, out var resolvedKey));
        Assert.Equal(handle, resolvedHandle);
        Assert.Equal(key, resolvedKey);
        Assert.True(table.TryGetKey(handle, out var handleKey));
        Assert.Equal(key, handleKey);
    }

    /// <summary>An empty key or the none handle is a programmer error.</summary>
    [Fact]
    public void Invalid_bindings_are_rejected()
    {
        var table = new ObserverAliasTable(4);

        _ = Assert.Throws<ArgumentException>(() => table.Assign(new EntityHandle(0, 1), EntityKey.Empty));
        _ = Assert.Throws<ArgumentException>(() => table.Assign(EntityHandle.None, Key(1)));
    }

    /// <summary>A non-positive capacity is rejected.</summary>
    [Fact]
    public void Capacity_must_be_positive()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new ObserverAliasTable(0));
    }
}
