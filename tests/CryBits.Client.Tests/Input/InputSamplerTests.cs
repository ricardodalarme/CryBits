using CryBits.Client.Input;

namespace CryBits.Client.Tests.Input;

/// <summary>The single-device-read-per-frame contract.</summary>
public sealed class InputSamplerTests
{
    [Fact]
    public void Poll_ReadsTheSourceOnceAndAppliesTheSample()
    {
        var source = new FakeSampleSource();
        source.Enqueue(new InputSample([InputControl.W]));
        var sampler = new InputSampler(source, InputActionMap.Parse("MoveUp = W"));

        sampler.Poll();

        Assert.Equal(1, source.ReadCount);
        Assert.Equal(1, sampler.PollCount);
        Assert.True(sampler.State.IsDown(InputAction.MoveUp));
    }

    [Fact]
    public void QueriesNeverReadTheSourceAgain()
    {
        var source = new FakeSampleSource();
        source.Enqueue(new InputSample([InputControl.W]));
        var sampler = new InputSampler(source, InputActionMap.Parse("MoveUp = W"));
        sampler.Poll();

        for (var i = 0; i < 5; i++)
        {
            _ = sampler.State.IsDown(InputAction.MoveUp);
            _ = sampler.State.WasPressed(InputAction.MoveUp);
            _ = sampler.State.MouseX;
        }

        Assert.Equal(1, source.ReadCount);
    }

    [Fact]
    public void EachPollIsExactlyOneRead()
    {
        var source = new FakeSampleSource();
        source.Enqueue(new InputSample([InputControl.W]));
        source.Enqueue(new InputSample([InputControl.W]));
        var sampler = new InputSampler(source, InputActionMap.Parse("MoveUp = W"));

        sampler.Poll();
        sampler.Poll();

        Assert.Equal(2, source.ReadCount);
        Assert.Equal(2, sampler.PollCount);
        Assert.False(sampler.State.WasPressed(InputAction.MoveUp));
    }

    [Fact]
    public void SetMap_RebindsTheStateWithoutANewPoll()
    {
        var source = new FakeSampleSource();
        source.Enqueue(new InputSample([InputControl.E]));
        var sampler = new InputSampler(source, InputActionMap.Parse("Attack = Q"));
        sampler.Poll();

        sampler.SetMap(InputActionMap.Parse("Attack = E"));

        Assert.Equal(1, source.ReadCount);
        Assert.True(sampler.State.IsDown(InputAction.Attack));
        Assert.False(sampler.State.WasPressed(InputAction.Attack));
    }

    [Fact]
    public void Constructor_RejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new InputSampler(null!, InputActionMap.Empty));
        Assert.Throws<ArgumentNullException>(() => new InputSampler(new FakeSampleSource(), null!));
    }
}

/// <summary>A queued <see cref="IInputSampleSource"/> that counts reads.</summary>
internal sealed class FakeSampleSource : IInputSampleSource
{
    private readonly Queue<InputSample> _samples = new();

    public int ReadCount { get; private set; }

    public void Enqueue(InputSample sample) => _samples.Enqueue(sample);

    public InputSample Read()
    {
        ReadCount++;
        return _samples.Count > 0 ? _samples.Dequeue() : InputSample.Empty;
    }
}
