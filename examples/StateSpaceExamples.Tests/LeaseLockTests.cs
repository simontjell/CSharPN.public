using CSharPN.Analysis;
using CSharPN.Core;
using CSharPN.Xunit;
using StateSpaceExamples.Locking;
using Xunit;
using Xunit.Abstractions;

namespace StateSpaceExamples.Tests;

// ─────────────────────────────────────────────────────────────────────────────
// The lease lock (examples/StateSpaceExamples/LeaseLock) verified by xUnit tests.
// Every test below runs against the full state space of the model, generated
// once per fixture: the tests are exhaustive over all interleavings and all
// outcomes of the free variable `slow` (is the write paused?), not samples.
// ─────────────────────────────────────────────────────────────────────────────

public sealed class FencedLockSpace : StateSpaceFixture<FencedLeaseLock>;
public sealed class NaiveLockSpace  : StateSpaceFixture<NaiveLeaseLock>;

/// <summary>Properties of the lease lock in front of a storage that checks fencing tokens.</summary>
public class FencedLeaseLockProperties(FencedLockSpace fx, ITestOutputHelper output)
    : IClassFixture<FencedLockSpace>
{
    private StateSpace Space => fx.Space;
    private FencedLeaseLock M => fx.Model;

    [Fact]
    public void The_state_space_is_complete()
    {
        output.WriteReport(Space);
        CpnAssert.Complete(Space);
    }

    // ── Safety ────────────────────────────────────────────────────────────────

    [Fact]
    public void Storage_never_accepts_a_stale_write() =>
        CpnAssert.AlwaysOnArcs(Space,
            a => a.Target.Marking(M.Storage).Single().Fence >= a.Source.Marking(M.Storage).Single().Fence,
            "the data in storage never goes back to an older lease");

    [Fact]
    public void Every_grant_gets_a_fresh_fencing_token() =>
        CpnAssert.Always(Space,
            s => s.Marking(M.Lock).Single().Fence + s.Marking(M.Budget).Single() == 3,
            "fence = number of grants so far");

    [Fact]
    public void The_system_only_stops_when_all_work_is_done() =>
        CpnAssert.NoDeadlocks(Space,
            isFinal: s => s.Marking(M.Idle).TotalCount == 2 && s.Marking(M.Budget).Single() == 0
                          && s.Marking(M.Lock).Single().IsFree,
            "every dead marking: budget spent, both clients idle, lock free");

    [Theory, PlacesOf(typeof(FencedLeaseLock))]
    public void Every_place_is_bounded(string place) =>
        CpnAssert.Bounded(Space, M.Place(place), bound: 3);

    // ── Liveness ──────────────────────────────────────────────────────────────

    [Theory, TransitionsOf(typeof(FencedLeaseLock))]
    public void No_transition_is_dead(string transition) =>
        CpnAssert.CanOccur(Space, transition);

    [Fact]
    public void Every_write_that_is_started_reaches_storage() =>
        CpnAssert.LeadsTo(Space,
            s => s.Marking(M.Writing).Any(),
            s => s.Marking(M.Writing).IsEmpty,
            "a write in flight eventually arrives");

    [Fact]
    public void A_held_lock_is_eventually_free_again() =>
        CpnAssert.Satisfies(Space,
            Ctl.AG(Ctl.Implies(
                Ctl.Atom("held", s => !s.Marking(M.Lock).Single().IsFree),
                Ctl.AF(Ctl.Atom("free", s => s.Marking(M.Lock).Single().IsFree)))));

    // ── What leases do not give you ───────────────────────────────────────────

    [Fact]
    public void Leases_alone_do_not_give_mutual_exclusion()
    {
        // Two clients can believe they hold the lock at the same time: this is why the
        // storage must check fencing tokens. Pinned as a known, expected violation.
        var cex = CpnAssert.Violated(Space.Never(
            s => s.Marking(M.Holding).TotalCount + s.Marking(M.Writing).TotalCount >= 2,
            "at most one client acts as lock holder"));

        output.WriteTrace(cex);
        Assert.Equal(["Acquire", "StartWrite", "Expire", "Acquire"], cex.TransitionNames);
        Assert.True(cex.Steps[1].Binding.Get<bool>("slow"), "the first holder was paused");
    }
}

/// <summary>The same lock in front of a storage that trusts it.</summary>
public class NaiveLeaseLockProperties(NaiveLockSpace fx, ITestOutputHelper output)
    : IClassFixture<NaiveLockSpace>
{
    [Fact]
    public void A_paused_client_overwrites_newer_data()
    {
        var m = fx.Model;
        var cex = CpnAssert.Violated(fx.Space.AlwaysOnArcs(
            a => a.Target.Marking(m.Storage).Single().Fence >= a.Source.Marking(m.Storage).Single().Fence,
            "the data in storage never goes back to an older lease"));

        output.WriteTrace(cex);
        var stale = cex.Steps[^1];
        Assert.Equal("Write", stale.Transition.Name);
        Assert.Equal(new Write(Client.A, 1), stale.Binding.Get<Write>("w"));
        Assert.Equal(new Stored(1, Client.A), cex.End.Marking(m.Storage).Single());
    }
}

/// <summary>Checks of the model itself rather than of the lock.</summary>
public class LeaseLockModelChecks
{
    [Fact]
    public void Every_inscription_is_a_function_of_its_binding()
    {
        // Runs every binding element twice and compares: catches inscriptions that read the
        // wall clock, random numbers or mutable state.
        var space = StateSpace.Generate(new FencedLeaseLock(), new StateSpaceOptions { CheckDeterminism = true });
        Assert.True(space.IsComplete);
    }

    [Fact]
    public void Time_equivalence_gives_the_same_verdicts_as_absolute_time()
    {
        var model = new FencedLeaseLock();
        var reduced  = StateSpace.Generate(model);
        var absolute = StateSpace.Generate(model, new StateSpaceOptions { TimeEquivalence = false });

        Assert.True(absolute.Nodes.Count > reduced.Nodes.Count);
        foreach (var space in new[] { reduced, absolute })
            CpnAssert.AlwaysOnArcs(space,
                a => a.Target.Marking(model.Storage).Single().Fence >= a.Source.Marking(model.Storage).Single().Fence);

        // In absolute time, the same final marking reached at different times is several
        // nodes; the outcomes (what is stored, the state of the lock) are the same.
        IEnumerable<string> Outcomes(StateSpace s) => s.DeadMarkings
            .Select(n => $"{n.Marking(model.Storage).Single()} {n.Marking(model.Lock).Single()}")
            .Distinct().Order();
        Assert.Equal(Outcomes(reduced), Outcomes(absolute));
    }

    [Fact]
    public void Counterexamples_replay_on_a_fresh_model()
    {
        var space = StateSpace.Generate(new NaiveLeaseLock());
        var m = (NaiveLeaseLock)space.Model;
        var cex = space.AlwaysOnArcs(a => a.Target.Marking(m.Storage).Single().Fence
                                          >= a.Source.Marking(m.Storage).Single().Fence).Counterexample!;

        var fresh = new NaiveLeaseLock();
        cex.Replay(fresh);
        Assert.Equal(new Stored(1, Client.A), fresh.Storage.Marking.Single());
    }
}
