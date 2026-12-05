using CSharPN.Analysis;
using CSharPN.Core;
using FluentAssertions;
using Xunit;

namespace CSharPN.Core.Tests.Analysis;

/// <summary>Corner cases of partial state spaces, timed bounds and the report.</summary>
public class StateSpaceCornerCases
{
    /// <summary>A chain 0 → 1 → 2 → 3 that stops: the marking at depth 3 is dead.</summary>
    private sealed class Chain : CpnModel
    {
        public Chain() : base("Chain")
        {
            var p = AddPlace("P", Multiset.Of(0));
            var n = new Var<int>("n");
            AddTransition("Next").Input(p, n).Guard(() => n.Val < 3).Output(p, () => n.Val + 1).Build();
        }
    }

    /// <summary>One token 7 on a timed place, re-stamped with a delay of 3 or 5 for ever.</summary>
    private sealed class Restamp : TimedCpnModel
    {
        public readonly Place<Timed<int>> P;

        public Restamp() : base("Restamp")
        {
            P = AddTimedPlace("P", Multiset.Of(Timed<int>.At(7, 0)));
            var x = new Var<int>("x");
            AddTransition("Short").TimedInput(P, x).TimedOutput(P, () => x.Val, 3).Build();
            AddTransition("Long").TimedInput(P, x).TimedOutput(P, () => x.Val, 5).Build();
        }
    }

    private sealed class Words : CpnModel
    {
        public Words() : base("Words")
        {
            AddPlace("S", Multiset.Of("b", "a"));
            AddPlace("B", Multiset.Of(true, false));
            AddPlace("N", Multiset.Of(10, 9));
        }
    }

    // ── Partial state spaces: what can occur in an unexpanded node is not known ──

    [Fact]
    public void An_invariant_about_what_can_occur_is_not_refuted_by_an_unexpanded_node()
    {
        // Inc can occur in every marking of the counter; the frontier node just has no arcs yet.
        var space = StateSpace.Generate(new CounterNet(), new StateSpaceOptions { MaxStates = 10 });

        var result = space.Always(n => n.CanOccur("Inc"));

        result.Verdict.Should().Be(Verdict.Inconclusive);
        result.Trace.Should().BeNull();
    }

    [Fact]
    public void An_unexpanded_node_is_not_a_witness_of_nothing_being_enabled()
    {
        var space = StateSpace.Generate(new CounterNet(), new StateSpaceOptions { MaxStates = 10 });

        space.Reachable(n => n.Outgoing.Count == 0).Verdict.Should().Be(Verdict.Inconclusive);
        space.Reachable(n => !n.Successors.Any()).Verdict.Should().Be(Verdict.Inconclusive);
    }

    [Fact]
    public void A_step_invariant_about_the_target_of_an_arc_is_left_open_at_the_frontier()
    {
        var space = StateSpace.Generate(new CounterNet(), new StateSpaceOptions { MaxStates = 10 });

        space.AlwaysOnArcs(a => a.Target.CanOccur("Inc")).Verdict.Should().Be(Verdict.Inconclusive);
    }

    [Fact]
    public void A_violation_in_an_expanded_node_is_still_conclusive_in_a_partial_state_space()
    {
        var net = new CounterNet();
        var space = StateSpace.Generate(net, new StateSpaceOptions { MaxStates = 10 });

        var result = space.Always(n => n.Marking(net.Counter).Single() < 3);

        result.Verdict.Should().Be(Verdict.Violated);
        result.Trace!.Steps.Should().HaveCount(3);
    }

    // ── Limits ──

    [Fact]
    public void A_depth_limit_reached_only_by_dead_markings_leaves_the_state_space_complete()
    {
        var space = StateSpace.Generate(new Chain(), new StateSpaceOptions { MaxDepth = 3 });

        space.Nodes.Should().HaveCount(4);
        space.IsComplete.Should().BeTrue();
        space.DeadMarkings.Should().ContainSingle().Which.Depth.Should().Be(3);
    }

    [Fact]
    public void A_depth_limit_that_cuts_something_off_gives_a_partial_state_space()
    {
        var space = StateSpace.Generate(new Chain(), new StateSpaceOptions { MaxDepth = 2 });

        space.IsComplete.Should().BeFalse();
        space.DeadMarkings.Should().BeEmpty();
    }

    // ── Timed places: bounds are bounds on colours ──

    [Fact]
    public void Multiset_bounds_of_a_timed_place_ignore_time_stamps()
    {
        var net = new Restamp();
        var space = StateSpace.Generate(net);

        space.Nodes.Count.Should().BeGreaterThan(1, "the token is seen with several time stamps");
        space.UpperMultisetBound(net.P).Equals(Multiset.Of(7)).Should().BeTrue();
        space.LowerMultisetBound(net.P).Equals(Multiset.Of(7)).Should().BeTrue();
        space.UpperBound(net.P).Should().Be(1);
    }

    // ── SCC graph ──

    [Fact]
    public void The_SCC_graph_is_the_same_object_for_every_caller()
    {
        var space = StateSpace.Generate(new NaivePhilosophers());

        var graphs = new SccGraph[32];
        Parallel.For(0, graphs.Length, i => graphs[i] = space.Scc);

        graphs.Should().OnlyContain(g => ReferenceEquals(g, graphs[0]));
        space.Live("TakeLeft").Verdict.Should().Be(Verdict.Violated, "the deadlock is a terminal component without TakeLeft");
    }

    [Fact]
    public void The_SCC_graph_follows_the_graph_as_it_is_expanded()
    {
        var space = StateSpace.Start(new MutexNet());
        space.Scc.Components.Should().ContainSingle();

        for (int i = 0; i < space.Nodes.Count; i++) space.Expand(space.Nodes[i]);

        space.Scc.Components.Should().ContainSingle().Which.Nodes.Should().HaveCount(3);
    }

    // ── Report ──

    [Fact]
    public void The_report_prints_multiset_bounds_as_markings_are_printed()
    {
        var text = StateSpace.Generate(new Words()).Report().ToString();

        text.Should().Contain("1`\"a\"++1`\"b\"");
        text.Should().Contain("1`false++1`true");
        text.Should().Contain("1`9++1`10");
    }

    [Fact]
    public void An_untimed_hierarchical_model_is_reported_as_untimed()
    {
        var model = new HierarchicalCpnModel("Top");
        model.AddPlace("P", Multiset.Of(1));

        StateSpace.Generate(model).Report().ToString().Should().NotContain("time equivalence");
    }
}
