using CSharPN.Analysis;
using CSharPN.Core;
using CSharPN.Xunit;
using StateSpaceExamples.OAuth;
using Xunit;
using Xunit.Abstractions;

namespace StateSpaceExamples.Tests;

// ─────────────────────────────────────────────────────────────────────────────
// The OAuth2 model of the PNSE'26 paper, revisited with state space analysis.
//
// Its state space is infinite: the code and token counters grow with every
// login. The tests therefore work on a partial state space (bounded
// exploration). A violation found in it is a real violation; the absence of
// one is only evidence, so such tests pass `allowPartial: true` and say so.
// ─────────────────────────────────────────────────────────────────────────────

public sealed class OAuth2Space : StateSpaceFixture<OAuth2>
{
    protected override StateSpaceOptions Options => new() { MaxStates = 5_000 };
}

public class OAuth2Properties(OAuth2Space fx, ITestOutputHelper output) : IClassFixture<OAuth2Space>
{
    private StateSpace Space => fx.Space;
    private OAuth2 M => fx.Model;

    private static bool Is(Session s, string user) => s.User.Name == user;

    [Fact]
    public void The_state_space_is_infinite_so_exploration_is_bounded()
    {
        output.WriteReport(Space);
        Assert.False(Space.IsComplete);
        Assert.Contains("MaxStates", Space.Status);
    }

    [Fact]
    public void Carol_never_logs_out_because_her_session_expires_first() =>
        // PNSE'26: "the OAuth2 model could be tested to ensure that Carol's session always
        // expires before she logs out". Carol browses for 15 time units; sessions live 12.
        CpnAssert.NeverOccurs(Space,
            a => a.Transition.Name == "Logout" && Is(a.Binding.Get<Session>("se"), "Carol"),
            "Carol never logs out", allowPartial: true);

    [Fact]
    public void Carols_session_does_expire()
    {
        var witness = Space.CanOccur("SessionExpire", a => Is(a.Binding.Get<Session>("exp"), "Carol"));
        CpnAssert.Holds(witness);
        output.WriteTrace(witness.Trace!);
    }

    [Fact]
    public void Alice_and_Bob_log_out_before_their_sessions_expire() =>
        CpnAssert.NeverOccurs(Space,
            a => a.Transition.Name == "SessionExpire" && !Is(a.Binding.Get<Session>("exp"), "Carol"),
            "only Carol's sessions expire", allowPartial: true);

    [Fact]
    public void At_most_one_session_per_user()
    {
        CpnAssert.Always(Space,
            s => s.Marking(M.LoggedIn).GroupBy(x => x.User).All(g => g.Count() == 1),
            "no user is logged in twice", allowPartial: true);
    }

    [Fact]
    public void Known_defect_timer_tokens_leak()
    {
        // A logout leaves the session's expiry timer behind, and an expiry leaves the
        // browse timer behind: nothing ever consumes them. The bound check refutes
        // boundedness conclusively, even on a partial state space.
        var expiry = M.Places.Single(p => p.Name == "Expiry");
        var cex = CpnAssert.Violated(Space.Always(s => s.TokenCount(expiry) <= 3, "Expiry holds at most 3 timers"));
        output.WriteTrace(cex);
        Assert.Contains("Logout", cex.TransitionNames);
    }
}
