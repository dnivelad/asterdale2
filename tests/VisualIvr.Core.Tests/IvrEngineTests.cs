using VisualIvr.Core.Sessions;

namespace VisualIvr.Core.Tests;

public class IvrEngineTests
{
    private readonly IvrEngine _engine = new(TestFlows.LoadDemo());

    private static CallSession NewSession() => new("s1", "demo", "4821", "1001", DateTimeOffset.UnixEpoch);

    [Fact]
    public void StartGreetsReadsCodeAndPlaysMainMenu()
    {
        var session = NewSession();

        var cmd = _engine.Start(session);

        Assert.Equal(
            ["sound:visualivr/demo/_welcome", "sound:visualivr/demo/_codeIntro", "digits:4821", "sound:visualivr/demo/main"],
            cmd.Media);
        Assert.Equal(FollowUp.None, cmd.FollowUp);
        Assert.Equal(SessionStatus.InMenu, session.Status);
        Assert.Equal("main", session.CurrentNodeId);
    }

    [Theory]
    [InlineData(InputSource.Keypad)]
    [InlineData(InputSource.Screen)]
    public void KeypadAndScreenNavigateTheSameWay(InputSource source)
    {
        var session = NewSession();
        _engine.Start(session);

        var cmd = _engine.HandleInput(session, "2", source);

        Assert.NotNull(cmd);
        Assert.Equal(["sound:visualivr/demo/support"], cmd.Media);
        Assert.Equal("support", session.CurrentNodeId);
        var last = session.History[^1];
        Assert.Equal(("support", "2", source), (last.NodeId, last.Key, last.Source));
    }

    [Fact]
    public void MessageNodePlaysThenContinuesAndShowsNotice()
    {
        var session = NewSession();
        _engine.Start(session);
        _engine.HandleInput(session, "2", InputSource.Keypad);

        var cmd = _engine.HandleInput(session, "1", InputSource.Screen);

        Assert.Equal(["sound:visualivr/demo/billing", "sound:visualivr/demo/support"], cmd!.Media);
        Assert.Equal("support", session.CurrentNodeId);
        Assert.Equal(SessionStatus.InMenu, session.Status);
        Assert.Contains("invoices", session.Notice);
    }

    [Fact]
    public void InvalidKeyReplaysMenuWithNotice()
    {
        var session = NewSession();
        _engine.Start(session);

        var cmd = _engine.HandleInput(session, "7", InputSource.Keypad);

        Assert.Equal(["sound:visualivr/demo/_invalid", "sound:visualivr/demo/main"], cmd!.Media);
        Assert.Equal("main", session.CurrentNodeId);
        Assert.NotNull(session.Notice);
    }

    [Fact]
    public void TransferNodeAsksForTransferAfterPromptAndIgnoresFurtherInput()
    {
        var session = NewSession();
        _engine.Start(session);

        var cmd = _engine.HandleInput(session, "1", InputSource.Screen);

        Assert.Equal(FollowUp.Transfer, cmd!.FollowUp);
        Assert.Equal("PJSIP/1002", cmd.Endpoint);
        Assert.Equal(SessionStatus.Transferring, session.Status);
        Assert.Null(_engine.HandleInput(session, "2", InputSource.Keypad));

        _engine.AgentConnected(session);
        Assert.Equal(SessionStatus.ConnectedToAgent, session.Status);
    }

    [Fact]
    public void FailedTransferReturnsToStartWithNotice()
    {
        var session = NewSession();
        _engine.Start(session);
        _engine.HandleInput(session, "1", InputSource.Keypad);

        var cmd = _engine.TransferFailed(session);

        Assert.Equal(["sound:visualivr/demo/_transferFailed", "sound:visualivr/demo/main"], cmd!.Media);
        Assert.Equal(SessionStatus.InMenu, session.Status);
        Assert.Equal("Sorry, nobody is available right now.", session.Notice);
    }

    [Fact]
    public void HangupNodeEndsAfterPrompt()
    {
        var session = NewSession();
        _engine.Start(session);

        var cmd = _engine.HandleInput(session, "9", InputSource.Keypad);

        Assert.Equal(FollowUp.Hangup, cmd!.FollowUp);
        Assert.Equal(SessionStatus.Ending, session.Status);
    }
}
