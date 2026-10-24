using CryBits.Client.Runtime.Connection;

namespace CryBits.Client.Tests.Connection;

/// <summary>The client session lifecycle, with caller-supplied time only.</summary>
public sealed class ClientSessionTests
{
    private static readonly ClientSessionState[] AllStates = Enum.GetValues<ClientSessionState>();
    private static readonly ClientSessionEvent[] AllEvents = Enum.GetValues<ClientSessionEvent>();

    [Fact]
    public void HappyPath_ReachesActiveAndReturnsToDisconnected()
    {
        var session = new ClientSession();

        Assert.Equal(ClientSessionState.Disconnected, session.State);
        Assert.False(session.CanSendCommands);

        AssertTransition(session, ClientSessionEvent.Connect, ClientSessionState.Connecting);
        AssertTransition(session, ClientSessionEvent.Connected, ClientSessionState.Handshaking);
        AssertTransition(session, ClientSessionEvent.HandshakeSucceeded, ClientSessionState.Authenticating);
        AssertTransition(session, ClientSessionEvent.Authenticated, ClientSessionState.CharacterSelect);
        AssertTransition(session, ClientSessionEvent.CharacterChosen, ClientSessionState.LoadingContent);
        AssertTransition(session, ClientSessionEvent.ContentLoaded, ClientSessionState.EnteringZone);
        AssertTransition(session, ClientSessionEvent.ZoneEntered, ClientSessionState.Active);

        Assert.True(session.CanSendCommands);
        Assert.True(session.CanApplySnapshots);
        Assert.Null(session.Deadline);

        AssertTransition(session, ClientSessionEvent.Disconnect, ClientSessionState.Draining);
        Assert.False(session.CanSendCommands);
        AssertTransition(session, ClientSessionEvent.Drained, ClientSessionState.Disconnected);
        Assert.True(session.IsClosed);
    }

    [Fact]
    public void TransitionalStates_CarryADeadlineAndInteractiveStatesDoNot()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 500 });

        session.Fire(ClientSessionEvent.Connect, 1_000);
        Assert.Equal(1_500, session.Deadline);

        session.Fire(ClientSessionEvent.Connected, 1_100);
        Assert.Equal(1_600, session.Deadline);

        session.Fire(ClientSessionEvent.HandshakeSucceeded, 1_200);
        session.Fire(ClientSessionEvent.Authenticated, 1_300);
        Assert.Equal(ClientSessionState.CharacterSelect, session.State);
        Assert.Null(session.Deadline);
    }

    [Fact]
    public void EveryOtherTransition_IsRefusedWithoutChangingState()
    {
        foreach (ClientSessionState state in AllStates)
        {
            foreach (ClientSessionEvent @event in AllEvents)
            {
                var session = SessionIn(state);
                ClientSessionTransition transition = session.Fire(@event, 0);

                if (@event == ClientSessionEvent.ConnectionLost && state != ClientSessionState.Disconnected)
                {
                    // A terminal path is a state move: Succeeded is true and Terminated names why.
                    Assert.True(transition.Succeeded);
                    Assert.True(transition.Terminated);
                    Assert.Equal(state, transition.From);
                    Assert.Equal(ClientSessionState.Disconnected, transition.To);
                    Assert.Equal(@event, transition.Event);
                    Assert.Equal(ClientSessionError.ConnectionLost, transition.Error);
                }
                else if (IsAllowed(state, @event))
                {
                    Assert.True(transition.Succeeded, $"{state} + {@event} should be allowed.");
                    Assert.Equal(state, transition.From);
                    Assert.NotEqual(state, transition.To);
                    Assert.Equal(@event, transition.Event);
                    Assert.Equal(ClientSessionError.None, transition.Error);
                }
                else
                {
                    Assert.False(transition.Succeeded, $"{state} + {@event} should be refused.");
                    Assert.False(transition.Terminated);
                    Assert.Equal(state, transition.From);
                    Assert.Equal(state, transition.To);
                    Assert.Equal(state, session.State);
                    Assert.Equal(ClientSessionError.InvalidTransition, transition.Error);
                }
            }
        }
    }

    [Fact]
    public void Advance_TimesOutATransitionalState()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 100 });
        session.Fire(ClientSessionEvent.Connect, 0);

        Assert.False(session.Advance(100));
        Assert.Equal(ClientSessionState.Connecting, session.State);

        Assert.True(session.Advance(101));
        Assert.Equal(ClientSessionState.Disconnected, session.State);
        Assert.Equal(ClientSessionError.Timeout, session.LastError);
    }

    [Fact]
    public void Fire_AfterTheDeadline_ReportsTimeoutAndCloses()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 100 });
        session.Fire(ClientSessionEvent.Connect, 0);

        ClientSessionTransition transition = session.Fire(ClientSessionEvent.Connected, 101);

        // The event moved the state, so it succeeded; it did so by terminating the session.
        Assert.True(transition.Succeeded);
        Assert.True(transition.Terminated);
        Assert.Equal(ClientSessionError.Timeout, transition.Error);
        Assert.Null(transition.Event);
        Assert.Equal(ClientSessionState.Disconnected, session.State);
    }

    [Fact]
    public void Disconnect_AfterTheDeadline_IsReportedAsATimeout()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 100 });
        session.Fire(ClientSessionEvent.Connect, 0);

        ClientSessionTransition transition = session.Fire(ClientSessionEvent.Disconnect, 200);

        Assert.True(transition.Terminated);
        Assert.Equal(ClientSessionError.Timeout, transition.Error);
        Assert.Equal(ClientSessionState.Disconnected, session.State);
    }

    [Fact]
    public void Reconnect_ClearsTheTerminalError()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 100 });
        session.Fire(ClientSessionEvent.Connect, 0);
        session.Advance(101);
        Assert.Equal(ClientSessionError.Timeout, session.LastError);

        ClientSessionTransition reconnect = session.Fire(ClientSessionEvent.Connect, 200);

        Assert.True(reconnect.Succeeded);
        Assert.Equal(ClientSessionState.Connecting, session.State);
        Assert.Equal(ClientSessionError.None, session.LastError);
        Assert.Equal(300, session.Deadline);
    }

    [Fact]
    public void ConnectionLost_LeavesATerminalErrorThatReconnectClears()
    {
        var session = SessionIn(ClientSessionState.Active);
        session.Fire(ClientSessionEvent.ConnectionLost, 0);
        Assert.Equal(ClientSessionError.ConnectionLost, session.LastError);

        session.Fire(ClientSessionEvent.Connect, 0);

        Assert.Equal(ClientSessionError.None, session.LastError);
        Assert.Equal(ClientSessionState.Connecting, session.State);
    }

    [Fact]
    public void Advance_AnInteractiveState_NeverTimesOut()
    {
        var session = SessionIn(ClientSessionState.Active);

        Assert.False(session.Advance(long.MaxValue));
        Assert.Equal(ClientSessionState.Active, session.State);
    }

    [Fact]
    public void Disconnect_BeforeActive_ClosesImmediately()
    {
        var session = SessionIn(ClientSessionState.LoadingContent);

        ClientSessionTransition transition = session.Fire(ClientSessionEvent.Disconnect, 0);

        Assert.True(transition.Succeeded);
        Assert.Equal(ClientSessionState.Disconnected, session.State);
    }

    [Fact]
    public void ConnectionLost_ClosesFromEveryLiveState()
    {
        foreach (ClientSessionState state in AllStates)
        {
            var session = SessionIn(state);
            ClientSessionTransition transition = session.Fire(ClientSessionEvent.ConnectionLost, 0);

            if (state == ClientSessionState.Disconnected)
            {
                Assert.False(transition.Succeeded);
                Assert.Equal(ClientSessionError.InvalidTransition, transition.Error);
                continue;
            }

            Assert.Equal(ClientSessionState.Disconnected, session.State);
            Assert.Equal(ClientSessionError.ConnectionLost, transition.Error);
        }
    }

    [Fact]
    public void Reset_ReturnsToDisconnectedAndClearsTheError()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 10 });
        session.Fire(ClientSessionEvent.Connect, 0);
        session.Advance(11);
        Assert.Equal(ClientSessionError.Timeout, session.LastError);

        session.Reset();

        Assert.Equal(ClientSessionState.Disconnected, session.State);
        Assert.Equal(ClientSessionError.None, session.LastError);
        Assert.Null(session.Deadline);

        Assert.True(session.Fire(ClientSessionEvent.Connect, 0).Succeeded);
    }

    [Fact]
    public void TwoSessionsWithTheSameFakeClock_BehaveIdentically()
    {
        ClientSessionState[] first = RunScript();
        ClientSessionState[] second = RunScript();

        Assert.Equal(first, second);
    }

    [Fact]
    public void NegativeClockValues_AreRejected()
    {
        var session = new ClientSession();

        Assert.Throws<ArgumentOutOfRangeException>(() => session.Fire(ClientSessionEvent.Connect, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Advance(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = -1 }));
    }

    [Fact]
    public void CanApplySnapshots_IsTrueOnlyWhileEnteringOrActive()
    {
        foreach (ClientSessionState state in AllStates)
        {
            var session = SessionIn(state);
            bool expected = state is ClientSessionState.EnteringZone or ClientSessionState.Active;

            Assert.Equal(expected, session.CanApplySnapshots);
        }
    }

    private static ClientSessionState[] RunScript()
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 1_000 });
        var trace = new List<ClientSessionState> { session.State };

        foreach (ClientSessionEvent @event in new[]
        {
            ClientSessionEvent.Connect,
            ClientSessionEvent.Connected,
            ClientSessionEvent.HandshakeSucceeded,
            ClientSessionEvent.Authenticated,
            ClientSessionEvent.CharacterChosen,
            ClientSessionEvent.ContentLoaded,
            ClientSessionEvent.ZoneEntered,
            ClientSessionEvent.Disconnect,
            ClientSessionEvent.Drained,
        })
        {
            session.Fire(@event, 10);
            trace.Add(session.State);
        }

        return [.. trace];
    }

    private static void AssertTransition(
        ClientSession session,
        ClientSessionEvent @event,
        ClientSessionState expected)
    {
        ClientSessionTransition transition = session.Fire(@event, 0);

        Assert.True(transition.Succeeded, $"{@event} should succeed from {transition.From}.");
        Assert.Equal(expected, session.State);
    }

    private static bool IsAllowed(ClientSessionState state, ClientSessionEvent @event)
    {
        return @event switch
        {
            ClientSessionEvent.Connect => state == ClientSessionState.Disconnected,
            ClientSessionEvent.Connected => state == ClientSessionState.Connecting,
            ClientSessionEvent.HandshakeSucceeded => state == ClientSessionState.Handshaking,
            ClientSessionEvent.Authenticated => state == ClientSessionState.Authenticating,
            ClientSessionEvent.CharacterChosen => state == ClientSessionState.CharacterSelect,
            ClientSessionEvent.ContentLoaded => state == ClientSessionState.LoadingContent,
            ClientSessionEvent.ZoneEntered => state == ClientSessionState.EnteringZone,
            ClientSessionEvent.Disconnect => state != ClientSessionState.Disconnected,
            ClientSessionEvent.Drained => state == ClientSessionState.Draining,
            ClientSessionEvent.ConnectionLost => state != ClientSessionState.Disconnected,
            _ => false,
        };
    }

    private static ClientSession SessionIn(ClientSessionState target)
    {
        var session = new ClientSession(new ClientSessionOptions { TransitionTimeoutUnits = 1_000_000 });

        foreach (ClientSessionEvent @event in HappyPathUntil(target))
        {
            session.Fire(@event, 0);
        }

        Assert.Equal(target, session.State);
        return session;
    }

    private static IEnumerable<ClientSessionEvent> HappyPathUntil(ClientSessionState target)
    {
        if (target == ClientSessionState.Disconnected)
        {
            yield break;
        }

        yield return ClientSessionEvent.Connect;

        if (target == ClientSessionState.Connecting)
        {
            yield break;
        }

        yield return ClientSessionEvent.Connected;

        if (target == ClientSessionState.Handshaking)
        {
            yield break;
        }

        yield return ClientSessionEvent.HandshakeSucceeded;

        if (target == ClientSessionState.Authenticating)
        {
            yield break;
        }

        yield return ClientSessionEvent.Authenticated;

        if (target == ClientSessionState.CharacterSelect)
        {
            yield break;
        }

        yield return ClientSessionEvent.CharacterChosen;

        if (target == ClientSessionState.LoadingContent)
        {
            yield break;
        }

        yield return ClientSessionEvent.ContentLoaded;

        if (target == ClientSessionState.EnteringZone)
        {
            yield break;
        }

        yield return ClientSessionEvent.ZoneEntered;

        if (target == ClientSessionState.Active)
        {
            yield break;
        }

        yield return ClientSessionEvent.Disconnect;

        if (target == ClientSessionState.Draining)
        {
            yield break;
        }

        yield return ClientSessionEvent.Drained;
    }
}
