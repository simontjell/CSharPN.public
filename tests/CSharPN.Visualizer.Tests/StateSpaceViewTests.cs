using CSharPN.Core;
using CSharPN.Visualizer.Layout;
using CSharPN.Visualizer.Services;
using FluentAssertions;
using Xunit;

namespace CSharPN.Visualizer.Tests;

/// <summary>
/// The state space view: the state graph is drawn from the current marking and grows one
/// marking at a time, as the user clicks the faded (unexpanded) markings.
/// </summary>
public class StateSpaceViewTests
{
    /// <summary>Two processes and a mutex: 3 markings; entering and leaving form two cycles.</summary>
    private sealed class Mutex : CpnModel
    {
        /// <param name="enterLosesProcess">An edited model: Enter no longer puts the process in Critical.</param>
        /// <param name="leaveKeepsMutex">An edited model: Leave no longer gives the mutex back.</param>
        public Mutex(bool enterLosesProcess = false, bool leaveKeepsMutex = false) : base("Mutex")
        {
            var idle     = AddPlace("Idle", Multiset.Of(1, 2));
            var critical = AddPlace<int>("Critical");
            var mutex    = AddPlace("Mutex", Multiset.Of(0));
            var p = new Var<int>("p");
            var m = new Var<int>("m");
            var enter = AddTransition("Enter").Input(idle, p).Input(mutex, m);
            if (!enterLosesProcess) enter = enter.Output(critical, p);
            enter.Build();
            var leave = AddTransition("Leave").Input(critical, p).Output(idle, p);
            if (!leaveKeepsMutex) leave = leave.Output(mutex, () => 0);
            leave.Build();
        }
    }

    /// <summary>A token that can stay (self-loop) or stop (dead marking).</summary>
    private sealed class StayOrStop : CpnModel
    {
        public StayOrStop() : base("StayOrStop")
        {
            var p = AddPlace("P", Multiset.Of(1));
            var q = AddPlace<int>("Q");
            var x = new Var<int>("x");
            AddTransition("Stay").Input(p, x).Output(p, x).Build();
            AddTransition("Stop").Input(p, x).Output(q, x).Build();
        }
    }

    private static async Task<SimulationService> Analysing(CpnModel model)
    {
        var sim = new SimulationService();
        await sim.LoadModelAsync(model, model.Name);
        await sim.SetModeAsync(ViewMode.StateSpace);
        return sim;
    }

    [Fact]
    public async Task Entering_the_view_draws_the_current_marking_and_its_successors_faded()
    {
        var sim = await Analysing(new Mutex());

        var graph = sim.StateGraph!;
        graph.Nodes.Should().HaveCount(3);
        graph.Nodes.Single(n => n.Initial).Expanded.Should().BeTrue();
        graph.Nodes.Where(n => !n.Initial).Should().OnlyContain(n => !n.Expanded);
        graph.Arcs.Select(a => a.Label).Should().BeEquivalentTo("Enter <p=1, m=0>", "Enter <p=2, m=0>");
        sim.SelectedState.Should().BeSameAs(sim.StateSpace!.Initial);
    }

    [Fact]
    public async Task The_graph_starts_at_the_marking_the_simulation_stands_in()
    {
        var sim = new SimulationService();
        await sim.LoadModelAsync(new Mutex(), "Mutex");
        await sim.StepAsync();                         // some process is now critical

        await sim.SetModeAsync(ViewMode.StateSpace);

        sim.StateGraph!.Arcs.Should().ContainSingle().Which.Label.Should().StartWith("Leave");
    }

    [Fact]
    public async Task Clicking_a_faded_marking_expands_it_and_arcs_to_known_markings_close_cycles()
    {
        var sim = await Analysing(new Mutex());
        var faded = sim.StateGraph!.Nodes.First(n => !n.Expanded).Id;

        await sim.OpenStateAsync(faded);

        var graph = sim.StateGraph!;
        graph.Nodes.Should().HaveCount(3, "leaving leads back to the start marking");
        graph.Nodes.Single(n => n.Id == faded).Expanded.Should().BeTrue();
        graph.Arcs.Should().Contain(a => a.From == faded && a.To == 1);
        sim.SelectedState!.Id.Should().Be(faded);
    }

    [Fact]
    public async Task Exploring_does_not_move_the_simulation()
    {
        var model = new Mutex();
        var sim = await Analysing(model);
        var before = model.GetState();

        foreach (var id in new[] { 2, 3 }) await sim.OpenStateAsync(id);

        model.GetState().Should().Be(before);
        sim.StateSpace!.IsComplete.Should().BeTrue();
    }

    [Fact]
    public async Task Self_loops_and_dead_markings_are_drawn()
    {
        var sim = await Analysing(new StayOrStop());
        var stopped = sim.StateGraph!.Arcs.Single(a => a.Label.StartsWith("Stop")).To;

        await sim.OpenStateAsync(stopped);

        var graph = sim.StateGraph!;
        graph.Arcs.Should().ContainSingle(a => a.From == a.To).Which.Path.Should().NotBeEmpty();
        graph.Nodes.Single(n => n.Id == stopped).Dead.Should().BeTrue();
        graph.Nodes.Single(n => n.Initial).Dead.Should().BeFalse();
    }

    [Fact]
    public async Task Simulating_from_a_marking_puts_the_net_in_it_and_returns_to_the_simulator()
    {
        var model = new Mutex();
        var sim = await Analysing(model);
        var target = sim.StateSpace!.Initial.Outgoing[0].Target;

        await sim.SimulateFromStateAsync(target.Id);

        sim.Mode.Should().Be(ViewMode.Simulator);
        sim.StateGraph.Should().BeNull();
        model.Places.Single(p => p.Name == "Critical").TotalTokenCount.Should().Be(1);
        sim.EnabledBindings.Should().ContainSingle().Which.Transition.Name.Should().Be("Leave");
    }

    [Fact]
    public async Task Leaving_the_view_drops_the_graph()
    {
        var sim = await Analysing(new Mutex());
        await sim.OpenStateAsync(2);

        await sim.SetModeAsync(ViewMode.Simulator);

        sim.StateSpace.Should().BeNull();
        sim.StateGraph.Should().BeNull();
    }

    [Fact]
    public async Task A_reload_keeps_the_markings_that_are_still_there_expanded_and_selected()
    {
        var sim = await Analysing(new Mutex());
        await sim.OpenStateAsync(2);
        var old = sim.StateSpace!;

        await sim.LoadModelAsync(new Mutex(), "Mutex", preserveMarking: true);

        var space = sim.StateSpace!;
        space.Should().NotBeSameAs(old, "the graph belongs to the new model");
        space.Model.Should().BeSameAs(sim.Model);
        space.Nodes.Where(n => n.IsExpanded).Select(n => n.Describe())
             .Should().BeEquivalentTo(old.Nodes.Where(n => n.IsExpanded).Select(n => n.Describe()));
        sim.SelectedState!.Describe().Should().Be(old[2].Describe());
        sim.StateGraph!.Nodes.Count(n => n.Expanded).Should().Be(2);
    }

    [Fact]
    public async Task A_reload_folds_a_marking_that_the_edit_changed()
    {
        var sim = await Analysing(new Mutex());
        await sim.OpenStateAsync(2);

        // Enter now leads to other markings than the ones that were expanded.
        await sim.LoadModelAsync(new Mutex(enterLosesProcess: true), "Mutex", preserveMarking: true);

        var space = sim.StateSpace!;
        space.Nodes.Where(n => n.IsExpanded).Should().Equal(space.Initial);
        sim.SelectedState.Should().BeSameAs(space.Initial);
    }

    [Fact]
    public async Task A_reload_shows_the_new_successors_of_a_marking_that_stays_expanded()
    {
        var sim = await Analysing(new Mutex());
        await sim.OpenStateAsync(2);                   // Leave leads back to the start marking

        await sim.LoadModelAsync(new Mutex(leaveKeepsMutex: true), "Mutex", preserveMarking: true);

        var space = sim.StateSpace!;
        var kept = space.Nodes.Single(n => n.IsExpanded && n != space.Initial);
        kept.Outgoing.Should().ContainSingle().Which.Target.Should().NotBe(space.Initial);
        kept.Outgoing[0].Target.IsExpanded.Should().BeFalse("it is a marking that was not there before");
    }

    [Fact]
    public async Task Restarting_the_graph_folds_everything_but_the_start_marking()
    {
        var sim = await Analysing(new Mutex());
        await sim.OpenStateAsync(2);

        await sim.RestartStateSpaceAsync();

        sim.StateSpace!.Nodes.Count(n => n.IsExpanded).Should().Be(1);
    }

    [Fact]
    public void Every_node_has_a_place_in_the_drawing_and_every_arc_a_path()
    {
        var model = new Mutex();
        var space = CSharPN.Analysis.StateSpace.Start(model);
        for (int i = 0; i < space.Nodes.Count; i++) space.Expand(space.Nodes[i]);

        var graph = StateGraphLayout.Compute(space);

        graph.Nodes.Should().HaveCount(3);
        graph.Nodes.Select(n => (n.X, n.Y)).Should().OnlyHaveUniqueItems();
        graph.Arcs.Should().HaveCount(4).And.OnlyContain(a => a.Path.StartsWith("M "));
        // Enter and Leave between the same two markings are drawn apart.
        var there = graph.Arcs.Single(a => a.From == 1 && a.To == 2);
        var back  = graph.Arcs.Single(a => a.From == 2 && a.To == 1);
        (there.LabelX, there.LabelY).Should().NotBe((back.LabelX, back.LabelY));
        graph.Nodes.Should().OnlyContain(n => n.X > 0 && n.X < graph.Width && n.Y > 0 && n.Y < graph.Height);
    }
}
