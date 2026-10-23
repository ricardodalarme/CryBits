using CryBits.Simulation.Buffers;

namespace CryBits.Simulation.Tests.Buffers;

/// <summary>
/// Verifies the phase-staged event buffer: two generations, next-phase visibility, per-type order, the
/// generation swap, and the abort-path reset.
/// </summary>
public sealed class EventBufferTests
{
    /// <summary>An event emitted in one phase is invisible in that phase and visible in the next one.</summary>
    [Fact]
    public void An_event_is_readable_only_in_the_next_phase()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(1));

        Assert.Equal(0, buffer.Phase);
        Assert.True(buffer.Read<BufferTickEvent>().IsEmpty);

        buffer.EndPhase();
        buffer.BeginPhase();

        Assert.Equal(1, buffer.Phase);
        Assert.Equal([1], Values(buffer.Read<BufferTickEvent>()));
    }

    /// <summary>Events of one type keep their emission order; types stay isolated.</summary>
    [Fact]
    public void Per_type_order_is_emission_order()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(1));
        buffer.Emit(new BufferPhaseEvent(10));
        buffer.Emit(new BufferTickEvent(2));
        buffer.EndPhase();
        buffer.BeginPhase();

        Assert.Equal([1, 2], Values(buffer.Read<BufferTickEvent>()));
        Assert.Equal([10], Values(buffer.Read<BufferPhaseEvent>()));
    }

    /// <summary>Every event of a generation survives the swap; nothing is dropped by ordering.</summary>
    [Fact]
    public void The_swap_drops_no_event()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        for (var i = 0; i < 64; i++)
        {
            buffer.Emit(new BufferTickEvent(i));
        }

        buffer.EndPhase();
        buffer.BeginPhase();

        var events = buffer.Read<BufferTickEvent>();
        Assert.Equal(64, events.Length);

        for (var i = 0; i < events.Length; i++)
        {
            Assert.Equal(i, events[i].Value);
        }
    }

    /// <summary>The generation that was readable is cleared once the following phase begins.</summary>
    [Fact]
    public void The_old_generation_is_cleared_when_the_next_phase_begins()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(1));
        buffer.EndPhase();

        buffer.BeginPhase();
        Assert.Equal([1], Values(buffer.Read<BufferTickEvent>()));

        buffer.EndPhase();
        buffer.BeginPhase();

        Assert.True(buffer.Read<BufferTickEvent>().IsEmpty);
    }

    /// <summary>A read before the first phase begins is empty rather than stale.</summary>
    [Fact]
    public void A_read_before_the_first_phase_is_empty()
    {
        var buffer = new EventBuffer();

        Assert.Equal(-1, buffer.Phase);
        Assert.True(buffer.Read<BufferTickEvent>().IsEmpty);
    }

    /// <summary>Reset discards both the pending and the readable generation and rewinds the phase state.</summary>
    [Fact]
    public void Reset_discards_pending_and_readable_events()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(1));
        buffer.EndPhase();
        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(2));

        buffer.Reset();

        Assert.Equal(-1, buffer.Phase);
        Assert.Equal(0, buffer.PendingCount);
        Assert.True(buffer.Read<BufferTickEvent>().IsEmpty);

        buffer.EndPhase();
        buffer.BeginPhase();

        Assert.True(buffer.Read<BufferTickEvent>().IsEmpty);
    }

    /// <summary>Clear returns the buffer to the initial phase state without leaving events behind.</summary>
    [Fact]
    public void Clear_returns_to_the_initial_phase()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        buffer.Emit(new BufferPhaseEvent(1));
        buffer.EndPhase();
        buffer.BeginPhase();
        buffer.Emit(new BufferPhaseEvent(2));

        buffer.Clear();

        Assert.Equal(-1, buffer.Phase);
        Assert.Equal(0, buffer.PendingCount);
        Assert.True(buffer.Read<BufferPhaseEvent>().IsEmpty);
    }

    /// <summary>Emitting after a clear still follows the normal phase protocol.</summary>
    [Fact]
    public void A_cleared_buffer_resumes_the_phase_protocol()
    {
        var buffer = new EventBuffer();
        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(1));
        buffer.Clear();

        buffer.BeginPhase();
        buffer.Emit(new BufferTickEvent(2));
        buffer.EndPhase();
        buffer.BeginPhase();

        Assert.Equal(1, buffer.Phase);
        Assert.Equal([2], Values(buffer.Read<BufferTickEvent>()));
    }

    /// <summary>Two buffers fed the same per-type sequence expose the same contents regardless of order of use.</summary>
    [Fact]
    public void Contents_do_not_depend_on_type_first_use_order()
    {
        var first = new EventBuffer();
        first.BeginPhase();
        first.Emit(new BufferTickEvent(1));
        first.Emit(new BufferPhaseEvent(10));
        first.EndPhase();
        first.BeginPhase();

        var second = new EventBuffer();
        second.BeginPhase();
        second.Emit(new BufferPhaseEvent(10));
        second.Emit(new BufferTickEvent(1));
        second.EndPhase();
        second.BeginPhase();

        Assert.Equal(Values(first.Read<BufferTickEvent>()), Values(second.Read<BufferTickEvent>()));
        Assert.Equal(Values(first.Read<BufferPhaseEvent>()), Values(second.Read<BufferPhaseEvent>()));
    }

    /// <summary>Emitting and reading a warmed buffer allocates nothing per event.</summary>
    [Fact]
    public void A_warm_emit_and_read_allocate_nothing()
    {
        var buffer = new EventBuffer();

        buffer.BeginPhase();
        _ = MeasureEmits(buffer, 100_000);
        buffer.EndPhase();
        buffer.BeginPhase();
        _ = MeasureEmits(buffer, 100_000);
        buffer.EndPhase();
        buffer.BeginPhase();

        var allocated = MeasureEmits(buffer, 1_000);

        Assert.Equal(0, allocated);
    }

    /// <summary>Runs the emit/read loop and reports the bytes it allocated on this thread.</summary>
    private static long MeasureEmits(EventBuffer buffer, int count)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < count; i++)
        {
            buffer.Emit(new BufferTickEvent(i));
            _ = buffer.Read<BufferTickEvent>();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>Projects the stored values of an event type.</summary>
    private static int[] Values(ReadOnlySpan<BufferTickEvent> events)
    {
        var values = new int[events.Length];
        for (var i = 0; i < events.Length; i++)
        {
            values[i] = events[i].Value;
        }

        return values;
    }

    /// <summary>Projects the stored values of an event type.</summary>
    private static int[] Values(ReadOnlySpan<BufferPhaseEvent> events)
    {
        var values = new int[events.Length];
        for (var i = 0; i < events.Length; i++)
        {
            values[i] = events[i].Value;
        }

        return values;
    }
}
