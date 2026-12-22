using CryBits.Networking.Errors;
using CryBits.Server.Options;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Sessions;

/// <summary>Verifies every legal and illegal session transition.</summary>
public sealed class SessionStateMachineTests
{
    private static SessionStateMachine Machine() => new(new SessionTimeoutOptions());

    [Fact]
    public void Starts_connecting()
    {
        Assert.Equal(SessionState.Connecting, Machine().State);
    }

    [Fact]
    public void Happy_path_reaches_active()
    {
        var machine = Machine();
        var now = 1_000L;

        Assert.True(machine.Apply(SessionTrigger.TransportAccepted, now).Success);
        Assert.True(machine.Apply(SessionTrigger.AuthenticationStarted, now).Success);
        Assert.True(machine.Apply(SessionTrigger.AuthenticationSucceeded, now).Success);
        Assert.True(machine.Apply(SessionTrigger.CharacterSelectionStarted, now).Success);
        Assert.True(machine.Apply(SessionTrigger.CharacterSelected, now).Success);
        Assert.True(machine.Apply(SessionTrigger.ContentLoadCompleted, now).Success);
        Assert.True(machine.Apply(SessionTrigger.ZoneEntered, now).Success);

        Assert.Equal(SessionState.Active, machine.State);
    }

    [Fact]
    public void Authentication_failure_closes()
    {
        var machine = Machine();
        machine.Apply(SessionTrigger.TransportAccepted, 0);
        machine.Apply(SessionTrigger.AuthenticationStarted, 0);

        var result = machine.Apply(SessionTrigger.AuthenticationFailed, 0);

        Assert.True(result.Success);
        Assert.Equal(SessionState.Closed, machine.State);
    }

    [Fact]
    public void Begin_drain_is_legal_from_every_open_state()
    {
        foreach (var state in Enum.GetValues<SessionState>())
        {
            if (state == SessionState.Closed)
            {
                continue;
            }

            Assert.True(SessionStateMachine.IsLegal(state, SessionTrigger.BeginDrain), state.ToString());
        }
    }

    [Fact]
    public void Close_is_legal_from_every_open_state()
    {
        foreach (var state in Enum.GetValues<SessionState>())
        {
            if (state == SessionState.Closed)
            {
                continue;
            }

            Assert.True(SessionStateMachine.IsLegal(state, SessionTrigger.Close), state.ToString());
        }
    }

    [Fact]
    public void Closed_state_rejects_every_trigger()
    {
        var machine = Machine();
        machine.Apply(SessionTrigger.Close, 0);

        foreach (var trigger in Enum.GetValues<SessionTrigger>())
        {
            var result = machine.Apply(trigger, 1);

            Assert.False(result.Success, trigger.ToString());
            Assert.Equal(ProtocolErrorCode.InvalidState, result.ErrorCode);
            Assert.Equal(SessionState.Closed, machine.State);
        }
    }

    [Theory]
    [InlineData(SessionState.Connecting, SessionTrigger.ZoneEntered)]
    [InlineData(SessionState.Connecting, SessionTrigger.AuthenticationSucceeded)]
    [InlineData(SessionState.Authenticating, SessionTrigger.CharacterSelectionStarted)]
    [InlineData(SessionState.Authenticated, SessionTrigger.CharacterSelected)]
    [InlineData(SessionState.SelectingCharacter, SessionTrigger.ContentLoadCompleted)]
    [InlineData(SessionState.LoadingContent, SessionTrigger.ZoneEntered)]
    [InlineData(SessionState.Active, SessionTrigger.AuthenticationSucceeded)]
    [InlineData(SessionState.Active, SessionTrigger.CharacterSelected)]
    public void Invalid_transition_is_rejected_with_invalid_state(SessionState state, SessionTrigger trigger)
    {
        Assert.False(SessionStateMachine.IsLegal(state, trigger));
    }

    [Fact]
    public void Timeout_advances_the_deadline_and_expires()
    {
        var machine = Machine();
        machine.Apply(SessionTrigger.TransportAccepted, 0);

        Assert.True(machine.HasDeadline);
        Assert.False(machine.IsExpired(10));
        Assert.True(machine.IsExpired(machine.Deadline));
    }

    [Fact]
    public void Zero_timeout_disables_the_deadline()
    {
        var machine = new SessionStateMachine(new SessionTimeoutOptions());
        machine.Apply(SessionTrigger.TransportAccepted, 0);

        var disabled = new SessionStateMachine(
            new SessionTimeoutOptions { AuthenticatingMilliseconds = 0 });
        disabled.Apply(SessionTrigger.TransportAccepted, 0);

        Assert.True(machine.HasDeadline);
        Assert.False(disabled.HasDeadline);
    }

    [Fact]
    public void Peer_protocol_error_is_terminal_in_every_state()
    {
        foreach (var state in Enum.GetValues<SessionState>())
        {
            if (state == SessionState.Closed)
            {
                continue;
            }

            Assert.True(SessionStateMachine.IsLegal(state, SessionTrigger.PeerProtocolError), state.ToString());
        }
    }
}
