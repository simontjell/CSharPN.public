using CSharPN.Analysis;
using CSharPN.Core;
using FluentAssertions;
using Xunit;

// ─────────────────────────────────────────────────────────────────────────────
// Tests of the state space generator and the behavioural properties of
// Jensen & Kristensen, "Coloured Petri Nets" (2009), Chapter 9 (state spaces,
// SCC graph, bounds, home and liveness properties) and Chapter 10 (timed state
// spaces and the time equivalence method). The nets are small enough that their
// state spaces can be drawn by hand; the expected numbers are derived in the
// comments.
// ─────────────────────────────────────────────────────────────────────────────
namespace CSharPN.Core.Tests.Analysis;

// ── Test nets ─────────────────────────────────────────────────────────────────

/// <summary>
/// Two processes and a mutex. Reachable markings: both idle (M1), 1 critical (M2),
/// 2 critical (M3); arcs M1→M2, M1→M3, M2→M1, M3→M1.
/// </summary>
internal sealed class MutexNet : CpnModel
{
    public readonly Place<int> Idle, Critical, Mutex;

    public MutexNet() : base("Mutex")
    {
        Idle     = AddPlace("Idle", Multiset.Of(1, 2));
        Critical = AddPlace<int>("Critical");
        Mutex    = AddPlace("Mutex", Multiset.Of(0));
        var p = new Var<int>("p");
        var m = new Var<int>("m");
        AddTransition("Enter").Input(Idle, p).Input(Mutex, m).Output(Critical, p).Build();
        AddTransition("Leave").Input(Critical, p).Output(Idle, p).Output(Mutex, () => 0).Build();
    }
}

/// <summary>
/// Two philosophers who pick up their forks one at a time — the textbook deadlock.
/// Markings: init; H1, H2 (philosopher i holds its left fork); H1H2 (both do: dead);
/// E1, E2 (philosopher i eats). Arcs: init→H1, init→H2, H1→H1H2, H2→H1H2, H1→E1,
/// H2→E2, E1→init, E2→init. SCCs: {init, H1, H2, E1, E2} and the terminal {H1H2}.
/// </summary>
internal sealed class NaivePhilosophers : CpnModel
{
    public readonly Place<int> Thinking, HasLeft, Eating, Forks;

    public NaivePhilosophers() : base("NaivePhilosophers")
    {
        Thinking = AddPlace("Thinking", Multiset.Of(1, 2));
        HasLeft  = AddPlace<int>("HasLeft");
        Eating   = AddPlace<int>("Eating");
        Forks    = AddPlace("Forks", Multiset.Of(1, 2));
        var p = new Var<int>("p");
        var f = new Var<int>("f");
        AddTransition("TakeLeft").Input(Thinking, p).Input(Forks, f).Guard(() => f.Val == p.Val)
            .Output(HasLeft, p).Build();
        AddTransition("TakeRight").Input(HasLeft, p).Input(Forks, f).Guard(() => f.Val == p.Val % 2 + 1)
            .Output(Eating, p).Build();
        AddTransition("Release").Input(Eating, p).Output(Thinking, p)
            .Output(Forks, () => Multiset.Of(p.Val, p.Val % 2 + 1)).Build();
    }
}

/// <summary>An unbounded counter: infinitely many reachable markings.</summary>
internal sealed class CounterNet : CpnModel
{
    public readonly Place<int> Counter;

    public CounterNet() : base("Counter")
    {
        Counter = AddPlace("Counter", Multiset.Of(0));
        var n = new Var<int>("n");
        AddTransition("Inc").Input(Counter, n).Output(Counter, () => n.Val + 1).Build();
    }
}

/// <summary>
/// A timed token that ticks every 5 time units, forever. In absolute time every tick is a
/// new marking; up to time equivalence there are two: the token ready now (initial) and the
/// token ready in 5.
/// </summary>
internal sealed class Ticker : TimedCpnModel
{
    public readonly Place<Timed<int>> Timer;

    public Ticker() : base("Ticker")
    {
        Timer = AddTimedPlace("Timer", Multiset.Of(Timed<int>.At(7, 0)));
        var x = new Var<int>("x");
        AddTransition("Tick").TimedInput(Timer, x).TimedOutput(Timer, () => x.Val, 5).Build();
    }
}

/// <summary>An output inscription that is not a function of its binding.</summary>
internal sealed class ImpureNet : CpnModel
{
    public ImpureNet() : base("Impure")
    {
        var src = AddPlace("Src", Multiset.Of(1));
        var dst = AddPlace<int>("Dst");
        var x = new Var<int>("x");
        AddTransition("Roll").Input(src, x).Output(dst, () => Random.Shared.Next(1_000_000), "rnd").Build();
    }
}

/// <summary>A domain method that throws for one reachable binding.</summary>
internal sealed class ThrowingNet : CpnModel
{
    public ThrowingNet() : base("Throwing")
    {
        var p = AddPlace("P", Multiset.Of(0));
        var x = new Var<int>("x");
        AddTransition("Step").Input(p, x).Guard(() => x.Val < 5)
            .Output(p, () => x.Val == 2 ? throw new DivideByZeroException("boom") : x.Val + 1, "x+1").Build();
    }
}

// ── Generation and statistics ────────────────────────────────────────────────

public class Generation
{
    [Fact]
    public void Nodes_are_reachable_markings_and_arcs_are_occurring_binding_elements()
    {
        var net = new MutexNet();
        var space = StateSpace.Generate(net);

        space.IsComplete.Should().BeTrue();
        space.Nodes.Should().HaveCount(3);
        space.Arcs.Should().HaveCount(4);
        space.Initial.Id.Should().Be(1);
        space.Initial.Marking(net.Idle).Should().BeEquivalentTo(Multiset.Of(1, 2));
        space.Arcs.Select(a => a.ToString()).Should().Contain(["Enter <p=1, m=0>", "Leave <p=2>"]);
    }

    [Fact]
    public void Generation_is_breadth_first_so_depth_is_the_shortest_distance()
    {
        var space = StateSpace.Generate(new NaivePhilosophers());
        space.Nodes.Select(n => n.Depth).Should().BeInAscendingOrder();
        space.DeadMarkings.Single().Depth.Should().Be(2);
    }

    [Fact]
    public void The_model_is_left_in_the_marking_it_had_before_generation()
    {
        var net = new NaivePhilosophers();
        var t = net.Transitions.First(x => x.Name == "TakeLeft");
        t.Fire(t.GetEnabledBindings()[0]);
        var before = net.GetState();

        StateSpace.Generate(net);

        net.GetState().Should().Be(before);
    }

    [Fact]
    public void Generation_starts_from_the_current_marking()
    {
        var net = new NaivePhilosophers();
        var t = net.Transitions.First(x => x.Name == "TakeLeft");
        t.Fire(t.GetEnabledBindings().First(b => (int)b.Values["p"] == 1));

        var space = StateSpace.Generate(net);

        space.Initial.Marking(net.HasLeft).Should().BeEquivalentTo(Multiset.Of(1));
        space.Nodes.Should().HaveCount(6); // the SCC is still reachable via E1 → init
    }

    [Fact]
    public void Free_variables_give_one_arc_per_value_of_their_colour_set()
    {
        var net = new SimpleProtocol();
        var space = StateSpace.Generate(net, new StateSpaceOptions { MaxStates = 50 });

        var afterSend = space.Initial.Outgoing.Single().Target;
        afterSend.Outgoing.Where(a => a.Transition.Name == "TransmitPacket")
            .Select(a => a.Binding.Get<bool>("success"))
            .Should().BeEquivalentTo([true, false]);
    }

    [Fact]
    public void A_limit_on_the_number_of_nodes_gives_a_partial_state_space()
    {
        var net = new CounterNet();
        var space = StateSpace.Generate(net, new StateSpaceOptions { MaxStates = 10 });

        space.IsComplete.Should().BeFalse();
        space.Status.Should().Contain("MaxStates");
        space.Nodes.Should().HaveCount(10);
        space.Nodes.Last().IsExpanded.Should().BeFalse();
        space.DeadMarkings.Should().BeEmpty("an unexpanded node is not a dead marking");
    }

    [Fact]
    public void A_depth_limit_gives_a_partial_state_space()
    {
        var space = StateSpace.Generate(new CounterNet(), new StateSpaceOptions { MaxDepth = 4 });
        space.IsComplete.Should().BeFalse();
        space.Nodes.Max(n => n.Depth).Should().Be(4);
    }
}

// ── Chapter 9: SCC graph, bounds, home and liveness properties ─────────────────

public class Behavioural_properties
{
    [Fact]
    public void The_SCC_graph_has_one_node_per_strongly_connected_component()
    {
        var space = StateSpace.Generate(new NaivePhilosophers());

        space.Scc.Components.Should().HaveCount(2);
        space.Scc.ArcCount.Should().Be(2, "H1→H1H2 and H2→H1H2 both lead into the terminal component");
        space.Scc.ComponentOf(space.Initial).Nodes.Should().HaveCount(5);
        space.Scc.Terminal.Single().Nodes.Single().IsDead.Should().BeTrue();
    }

    [Fact]
    public void Integer_and_multiset_bounds()
    {
        var net = new MutexNet();
        var space = StateSpace.Generate(net);

        space.UpperBound(net.Critical).Should().Be(1);
        space.LowerBound(net.Critical).Should().Be(0);
        space.UpperBound(net.Idle).Should().Be(2);
        space.LowerBound(net.Idle).Should().Be(1);
        space.UpperMultisetBound(net.Critical).Should().BeEquivalentTo(Multiset.Of(1, 2));
        space.LowerMultisetBound(net.Critical).Should().BeEmpty();
        space.LowerMultisetBound(net.Idle).Should().BeEmpty();
        space.LowerMultisetBound(net.Mutex).Should().BeEmpty();
    }

    [Fact]
    public void Home_markings_are_the_nodes_of_the_unique_terminal_component()
    {
        var mutex = StateSpace.Generate(new MutexNet()).Report();
        mutex.HomeMarkings.Should().HaveCount(3);

        var phil = StateSpace.Generate(new NaivePhilosophers()).Report();
        phil.HomeMarkings!.Single().IsDead.Should().BeTrue("the deadlock is reachable from everywhere");
    }

    [Fact]
    public void Dead_and_live_transitions()
    {
        var mutex = StateSpace.Generate(new MutexNet()).Report();
        mutex.LiveTransitions.Should().BeEquivalentTo(["Enter", "Leave"]);
        mutex.DeadTransitions.Should().BeEmpty();
        mutex.DeadMarkings.Should().BeEmpty();

        var phil = StateSpace.Generate(new NaivePhilosophers()).Report();
        phil.LiveTransitions.Should().BeEmpty("no transition can occur in the dead marking");
        phil.DeadTransitions.Should().BeEmpty();
        phil.DeadMarkings.Should().ContainSingle();
    }

    [Fact]
    public void The_report_follows_the_layout_of_CPN_Tools()
    {
        var text = StateSpace.Generate(new NaivePhilosophers()).Report().ToString();
        text.Should().Contain("Statistics").And.Contain("Nodes:  6").And.Contain("Arcs:   8")
            .And.Contain("Best Integer Bounds").And.Contain("Home Markings: 1 [")
            .And.Contain("Dead Markings: 1 [").And.Contain("Live Transition Instances: None");
    }

    [Fact]
    public void Home_and_liveness_properties_are_not_reported_for_a_partial_state_space()
    {
        var report = StateSpace.Generate(new CounterNet(), new StateSpaceOptions { MaxStates = 5 }).Report();
        report.HomeMarkings.Should().BeNull();
        report.LiveTransitions.Should().BeNull();
        report.ToString().Should().Contain("partial state space");
    }
}

// ── Property queries with counterexamples ────────────────────────────────────

public class Properties
{
    [Fact]
    public void An_invariant_that_holds()
    {
        var net = new MutexNet();
        var r = StateSpace.Generate(net).Always(n => n.Marking(net.Critical).TotalCount <= 1, "mutual exclusion");
        r.Verdict.Should().Be(Verdict.Holds);
        r.Trace.Should().BeNull();
    }

    [Fact]
    public void A_violated_invariant_comes_with_a_shortest_counterexample()
    {
        var net = new NaivePhilosophers();
        var r = StateSpace.Generate(net).NoDeadlocks();

        r.Verdict.Should().Be(Verdict.Violated);
        r.Counterexample!.TransitionNames.Should().Equal("TakeLeft", "TakeLeft");
        r.Counterexample.End.IsDead.Should().BeTrue();
        r.ToString().Should().Contain("Counterexample (2 steps)").And.Contain("is a dead marking");
    }

    [Fact]
    public void Dead_markings_can_be_declared_proper_final_markings()
    {
        var net = new NaivePhilosophers();
        StateSpace.Generate(net).NoDeadlocks(n => n.Marking(net.HasLeft).TotalCount == 2)
            .Verdict.Should().Be(Verdict.Holds);
    }

    [Fact]
    public void Reachability_holds_with_a_witness()
    {
        var net = new NaivePhilosophers();
        var r = StateSpace.Generate(net).Reachable(n => n.Marking(net.Eating).Count(2) == 1);
        r.Holds.Should().BeTrue();
        r.Trace!.TransitionNames.Should().Equal("TakeLeft", "TakeRight");
    }

    [Fact]
    public void A_violation_found_in_a_partial_state_space_is_conclusive_but_absence_is_not()
    {
        var net = new CounterNet();
        var space = StateSpace.Generate(net, new StateSpaceOptions { MaxStates = 10 });

        space.Always(n => n.Marking(net.Counter).Single() < 5).Verdict.Should().Be(Verdict.Violated);
        space.Always(n => n.Marking(net.Counter).Single() < 100).Verdict.Should().Be(Verdict.Inconclusive);
        space.Reachable(n => n.Marking(net.Counter).Single() == 3).Verdict.Should().Be(Verdict.Holds);
        space.Reachable(n => n.Marking(net.Counter).Single() == -1).Verdict.Should().Be(Verdict.Inconclusive);
    }

    [Fact]
    public void Step_invariants_see_source_binding_and_target()
    {
        var net = new CounterNet();
        var n = net.Transitions.Single().Name;
        var space = StateSpace.Generate(net, new StateSpaceOptions { MaxStates = 20 });

        space.AlwaysOnArcs(a => a.Target.Marking(net.Counter).Single() > a.Source.Marking(net.Counter).Single(),
                           "the counter increases").Verdict.Should().Be(Verdict.Inconclusive);

        var r = space.NeverOccurs(a => a.Transition.Name == n && a.Binding.Get<int>("n") == 7);
        r.Verdict.Should().Be(Verdict.Violated);
        r.Counterexample!.Steps.Should().HaveCount(8);
        r.Counterexample.Steps[^1].Binding.Get<int>("n").Should().Be(7);
    }

    [Fact]
    public void Transitions_that_can_occur_and_live_transitions()
    {
        var space = StateSpace.Generate(new NaivePhilosophers());
        space.CanOccur("Release").Holds.Should().BeTrue();
        space.CanOccur("Release").Trace!.TransitionNames.Should().Equal("TakeLeft", "TakeRight", "Release");

        var live = space.Live("Release");
        live.Verdict.Should().Be(Verdict.Violated);
        live.Counterexample!.End.IsDead.Should().BeTrue();
    }

    [Fact]
    public void Eventually_fails_on_an_unfair_cycle()
    {
        // Process 2 can enter and leave forever while process 1 waits: AF (1 critical) fails.
        var net = new MutexNet();
        var r = StateSpace.Generate(net).Eventually(n => n.Marking(net.Critical).Count(1) == 1, "process 1 enters");

        r.Verdict.Should().Be(Verdict.Violated);
        r.Counterexample!.LoopStart.Should().NotBeNull();
        r.Counterexample.Steps.Should().OnlyContain(s => s.Binding.Get<int>("p") == 2);
        r.ToString().Should().Contain("cycle");
    }

    [Fact]
    public void Leads_to()
    {
        var net = new MutexNet();
        var space = StateSpace.Generate(net);
        // A process in its critical section must leave: nothing else can occur.
        space.LeadsTo(n => n.Marking(net.Critical).Count(1) == 1, n => n.Marking(net.Idle).Count(1) == 1)
            .Holds.Should().BeTrue();

        // But a waiting process need not get in: process 2 may overtake it forever.
        var r = space.LeadsTo(n => n.Marking(net.Idle).Count(1) == 1, n => n.Marking(net.Critical).Count(1) == 1,
                              "a waiting process eventually enters");
        r.Verdict.Should().Be(Verdict.Violated);
        r.Counterexample!.LoopStart.Should().NotBeNull();
    }

    [Fact]
    public void Home_predicate()
    {
        var net = new NaivePhilosophers();
        var space = StateSpace.Generate(net);
        space.AlwaysReachable(n => n.IsDead).Holds.Should().BeTrue();
        space.AlwaysReachable(n => n == space.Initial).Verdict.Should().Be(Verdict.Violated);
    }
}

// ── CTL ───────────────────────────────────────────────────────────────────────

public class Ctl_model_checking
{
    private readonly NaivePhilosophers _net = new();
    private readonly StateSpace _space;

    public Ctl_model_checking() => _space = StateSpace.Generate(_net);

    private Ctl Eating(int p) => Ctl.Atom($"eating({p})", n => n.Marking(_net.Eating).Count(p) == 1);

    [Fact]
    public void EF_and_AG()
    {
        _space.Check(Ctl.EF(Ctl.Dead)).Holds.Should().BeTrue();
        var r = _space.Check(Ctl.AG(!Ctl.Dead));
        r.Holds.Should().BeFalse();
        r.Counterexample!.TransitionNames.Should().Equal("TakeLeft", "TakeLeft");
    }

    [Fact]
    public void AF_over_maximal_paths_fails_on_a_cycle()
    {
        var r = _space.Check(Ctl.AF(Ctl.Dead));
        r.Holds.Should().BeFalse("the philosophers may eat in turns forever");
        r.Counterexample!.LoopStart.Should().NotBeNull();
    }

    [Fact]
    public void AF_over_maximal_paths_fails_on_a_path_to_a_dead_marking()
    {
        var r = _space.Check(Ctl.AF(Eating(1)));
        r.Holds.Should().BeFalse();
        // Either a cycle through philosopher 2 or the deadlock; both avoid eating(1).
        r.Counterexample!.Nodes.Should().OnlyContain(n => n.Marking(_net.Eating).Count(1) == 0);
    }

    [Fact]
    public void EG_holds_in_a_dead_marking_that_satisfies_its_argument()
    {
        var sat = _space.Satisfying(Ctl.EG(Ctl.Dead));
        sat.Should().ContainSingle().Which.IsDead.Should().BeTrue();
    }

    [Fact]
    public void AX_is_vacuously_true_in_a_dead_marking()
    {
        _space.Satisfying(Ctl.AX(Ctl.False)).Should().ContainSingle().Which.IsDead.Should().BeTrue();
        _space.Satisfying(Ctl.EX(Ctl.True)).Should().HaveCount(5);
    }

    [Fact]
    public void Until()
    {
        // From the initial marking, nobody eats until someone holds a fork.
        var holds = Ctl.Atom("someone holds a fork", n => n.Marking(_net.HasLeft).TotalCount > 0);
        var noEating = Ctl.Atom("nobody eats", n => n.Marking(_net.Eating).IsEmpty);
        _space.Check(Ctl.AU(noEating, holds)).Holds.Should().BeTrue();
        _space.Check(Ctl.EU(noEating, Eating(1))).Trace!.TransitionNames.Should().Equal("TakeLeft", "TakeRight");
        // Nobody can eat without first holding a fork.
        _space.Check(Ctl.EU(!holds, Eating(1))).Holds.Should().BeFalse();
    }

    [Fact]
    public void Response_counterexample_leads_to_the_trigger_and_then_avoids_the_response()
    {
        var holds1 = Ctl.Atom("P1 holds its left fork", n => n.Marking(_net.HasLeft).Count(1) == 1);
        var r = _space.Check(Ctl.AG(Ctl.Implies(holds1, Ctl.AF(Eating(1)))));
        r.Holds.Should().BeFalse();
        r.Counterexample!.TransitionNames[0].Should().Be("TakeLeft");
        r.Counterexample.EndsInDeadMarking.Should().BeTrue();
    }

    [Fact]
    public void Formulas_print_in_CTL_notation()
    {
        Ctl.AG(Ctl.Implies(Eating(1), Ctl.AF(!Eating(1)))).ToString()
            .Should().Be("AG (eating(1) ⇒ AF ¬eating(1))");
    }

    [Fact]
    public void CTL_on_a_partial_state_space_is_inconclusive()
    {
        var space = StateSpace.Generate(new CounterNet(), new StateSpaceOptions { MaxStates = 3 });
        space.Check(Ctl.AG(Ctl.True)).Verdict.Should().Be(Verdict.Inconclusive);
    }
}

// ── Chapter 10: timed state spaces ───────────────────────────────────────────

public class Timed_state_spaces
{
    [Fact]
    public void In_absolute_time_a_cyclic_timed_model_has_an_infinite_state_space()
    {
        var net = new Ticker();
        var space = StateSpace.Generate(net, new StateSpaceOptions { TimeEquivalence = false, MaxStates = 20 });
        space.IsComplete.Should().BeFalse();
        space.Nodes.Select(n => n.Clock.Value).Should().BeInAscendingOrder();
        space.Nodes.Last().Clock.Value.Should().BeGreaterThan(50);
    }

    [Fact]
    public void Time_equivalence_folds_markings_that_differ_by_a_shift_of_the_clock()
    {
        var net = new Ticker();
        var space = StateSpace.Generate(net);

        space.IsComplete.Should().BeTrue();
        space.Nodes.Should().HaveCount(2);
        space.Nodes[1].Marking(net.Timer).Single().ReadyAt.Value.Should().Be(5, "time stamps are relative to the clock");
        var loop = space.Nodes[1].Outgoing.Single();
        loop.Target.Should().BeSameAs(space.Nodes[1]);
        loop.Delay.Should().Be(5, "the clock advanced 5 units before Tick could occur");
    }

    [Fact]
    public void Traces_of_timed_models_show_model_time()
    {
        var net = new Ticker();
        var space = StateSpace.Generate(net);
        var trace = space.Check(Ctl.EG(Ctl.True)).Trace!;
        trace.ToString().Should().Contain("@0").And.Contain("@5");
    }

    [Fact]
    public void Time_stamps_in_the_past_are_normalised_to_zero()
    {
        var p = (IPlaceInternal)new Place<Timed<string>>("P",
            Multiset.Of(Timed<string>.At("a", 3), Timed<string>.At("a", 8), Timed<string>.At("b", 12)));
        var normal = (Multiset<Timed<string>>)p.NormaliseTime(p.GetMarkingObject(), new CpnTime(10));
        normal.Should().BeEquivalentTo(Multiset.Of(Timed<string>.At("a", 0), Timed<string>.At("a", 0), Timed<string>.At("b", 2)));
        normal.Colours().Should().BeEquivalentTo(Multiset.Of("a", "a", "b"));
    }

    [Fact]
    public void The_model_clock_is_restored_after_generation()
    {
        var net = new Ticker();
        StateSpace.Generate(net);
        net.GlobalClock.Should().Be(CpnTime.Zero);
    }
}

// ── Models that are not what the state space assumes ─────────────────────────

public class Model_errors
{
    [Fact]
    public void An_inscription_that_throws_in_a_reachable_marking_is_reported_with_a_trace()
    {
        var act = () => StateSpace.Generate(new ThrowingNet());
        var ex = act.Should().Throw<StateSpaceException>().Which;
        ex.Trace.Steps.Should().HaveCount(2);
        ex.Message.Should().Contain("Step").And.Contain("boom");
        ex.InnerException.Should().NotBeNull();
    }

    [Fact]
    public void A_non_deterministic_inscription_is_detected_on_request()
    {
        var act = () => StateSpace.Generate(new ImpureNet(), new StateSpaceOptions { CheckDeterminism = true });
        act.Should().Throw<StateSpaceException>().WithMessage("*not deterministic*");
    }

    [Fact]
    public void Traces_can_be_replayed_on_a_fresh_instance_of_the_model()
    {
        var space = StateSpace.Generate(new NaivePhilosophers());
        var cex = space.NoDeadlocks().Counterexample!;

        var fresh = new NaivePhilosophers();
        cex.Replay(fresh);

        fresh.GetState().Should().Be(cex.End.State);
    }
}
