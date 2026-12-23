using CryBits.Client.Script;

namespace CryBits.Client.Tests;

public sealed class AgentInputTests
{
    [Fact]
    public void The_end_of_input_is_seen_while_commands_are_still_queued()
    {
        var input = AgentInput.Start(new StringReader("wait 1e9\nlook"));

        Assert.True(SpinWait.SpinUntil(() => input.Closed, TimeSpan.FromSeconds(10)));
        Assert.True(input.TryTake(out var first));
        Assert.Equal("wait 1e9", first);
    }
}
