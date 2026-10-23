using CryBits.Simulation.Buffers;
using System.Runtime.CompilerServices;

namespace CryBits.Simulation.Tests.Buffers;

/// <summary>
/// Verifies the typed command buffer: per-type order, isolation, unknown types, clearing, determinism,
/// and the allocation-free steady state.
/// </summary>
public sealed class CommandBufferTests
{
    /// <summary>Commands of one type keep their insertion order and never leak into another type.</summary>
    [Fact]
    public void Commands_of_one_type_keep_order_and_stay_isolated()
    {
        var buffer = new CommandBuffer();

        buffer.Add(new BufferPing(1));
        buffer.Add(new BufferPong(10));
        buffer.Add(new BufferPing(2));
        buffer.Add(new BufferPing(3));

        Assert.Equal([1, 2, 3], Values(buffer.Get<BufferPing>()));
        Assert.Equal([10], Values(buffer.Get<BufferPong>()));
    }

    /// <summary>A type the buffer never held reads as an empty span instead of throwing.</summary>
    [Fact]
    public void An_unknown_command_type_reads_empty()
    {
        var buffer = new CommandBuffer();
        buffer.Add(new BufferPing(1));

        Assert.True(buffer.Get<BufferPong>().IsEmpty);
        Assert.True(buffer.Get<int>().IsEmpty);
    }

    /// <summary>The count and the registered type list describe the pending commands only.</summary>
    [Fact]
    public void Count_and_registered_types_track_first_use()
    {
        var buffer = new CommandBuffer();

        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.RegisteredTypes);

        buffer.Add(new BufferPong(1));
        buffer.Add(new BufferPing(2));
        buffer.Add(new BufferPong(3));

        Assert.Equal(3, buffer.Count);
        Assert.Equal([typeof(BufferPong), typeof(BufferPing)], buffer.RegisteredTypes);
    }

    /// <summary>Clearing drops every typed list, so a later read cannot observe an old value.</summary>
    [Fact]
    public void Clear_drops_every_typed_list()
    {
        var buffer = new CommandBuffer();
        buffer.Add(new BufferPing(1));
        buffer.Add(new BufferPong(2));

        buffer.Clear();

        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.RegisteredTypes);
        Assert.True(buffer.Get<BufferPing>().IsEmpty);
        Assert.True(buffer.Get<BufferPong>().IsEmpty);

        buffer.Add(new BufferPing(3));

        Assert.Equal([3], Values(buffer.Get<BufferPing>()));
    }

    /// <summary>A fresh buffer reads empty for every type.</summary>
    [Fact]
    public void A_fresh_buffer_reads_empty()
    {
        var buffer = new CommandBuffer();

        Assert.Equal(0, buffer.Count);
        Assert.True(buffer.Get<BufferPing>().IsEmpty);
    }

    /// <summary>
    /// The per-type contents of two buffers are identical when they hold the same per-type sequence, even
    /// when the types were first used in a different order.
    /// </summary>
    [Fact]
    public void Contents_do_not_depend_on_type_first_use_order()
    {
        var first = new CommandBuffer();
        first.Add(new BufferPing(1));
        first.Add(new BufferPong(10));
        first.Add(new BufferPing(2));

        var second = new CommandBuffer();
        second.Add(new BufferPong(10));
        second.Add(new BufferPing(1));
        second.Add(new BufferPing(2));

        Assert.Equal(Values(first.Get<BufferPing>()), Values(second.Get<BufferPing>()));
        Assert.Equal(Values(first.Get<BufferPong>()), Values(second.Get<BufferPong>()));
        Assert.Equal(first.Count, second.Count);
    }

    /// <summary>Adding and reading a warmed buffer allocates nothing per command.</summary>
    [Fact]
    public void A_warm_add_and_read_allocate_nothing()
    {
        var buffer = new CommandBuffer();

        _ = MeasureAdds(buffer, 100_000);
        var allocated = MeasureAdds(buffer, 1_000);

        Assert.Equal(0, allocated);
    }

    /// <summary>Runs the add/read loop and reports the bytes it allocated on this thread.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MeasureAdds(CommandBuffer buffer, int count)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < count; i++)
        {
            buffer.Add(new BufferPing(i));
            _ = buffer.Get<BufferPing>();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>Projects the stored values of a command type.</summary>
    private static int[] Values(ReadOnlySpan<BufferPing> commands)
    {
        var values = new int[commands.Length];
        for (var i = 0; i < commands.Length; i++)
        {
            values[i] = commands[i].Value;
        }

        return values;
    }

    /// <summary>Projects the stored values of a command type.</summary>
    private static int[] Values(ReadOnlySpan<BufferPong> commands)
    {
        var values = new int[commands.Length];
        for (var i = 0; i < commands.Length; i++)
        {
            values[i] = commands[i].Value;
        }

        return values;
    }
}
