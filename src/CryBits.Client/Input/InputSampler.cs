namespace CryBits.Client.Input;

/// <summary>
/// Pulls one neutral sample per frame and feeds the action state.
/// </summary>
/// <remarks>
/// The sampler is the single place a real device is read. A host calls <see cref="Poll"/> once at the
/// top of a frame and then reads <see cref="State"/> from any number of systems; a query never touches
/// the device, so one frame has exactly one device snapshot.
/// </remarks>
public sealed class InputSampler
{
    private readonly IInputSampleSource _source;

    /// <summary>Creates a sampler over a device source and an action map.</summary>
    /// <param name="source">The device source; must not be <see langword="null"/>.</param>
    /// <param name="map">The action map; must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public InputSampler(IInputSampleSource source, InputActionMap map)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(map);

        _source = source;
        State = new InputState(map);
    }

    /// <summary>The action state fed by this sampler.</summary>
    public InputState State { get; }

    /// <summary>The number of device reads since construction; one per <see cref="Poll"/>.</summary>
    public int PollCount { get; private set; }

    /// <summary>Reads the device once and applies the sample.</summary>
    public void Poll()
    {
        State.Sample(_source.Read());
        PollCount++;
    }

    /// <summary>Rebinds every action without dropping the current hold.</summary>
    /// <param name="map">The new map; must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    public void SetMap(InputActionMap map) => State.SetMap(map);
}
