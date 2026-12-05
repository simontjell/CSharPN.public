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
        public Mutex() : base("Mutex")
        {
            var idle     = AddPlace("Idle", Multiset.Of(1, 2));
            var critical = AddPlace<int>("Critical");
            var mutex    = AddPlace("Mutex", Multiset.Of(0));
            var p = new Var<int>("p");
            var m = new Var<int>("m");
            AddTransition("Enter").Input(idle, p).Input(mutex, m).Output(critical, p).Build();
            AddTransition("Leave").Input(critical, p).Output(idle, p).Output(mutex, () => 0).Build();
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
    public async Task Leaving_the_view_drops_the_graph_and_a_reload_restarts_it()
    {
        var sim = await Analysing(new Mutex());
        await sim.OpenStateAsync(2);

        await sim.LoadModelAsync(new Mutex(), "Mutex", preserveMarking: true);
        sim.StateSpace!.Nodes.Count(n => n.IsExpanded).Should().Be(1, "the graph belongs to the new model");

        await sim.SetModeAsync(ViewMode.Simulator);
        sim.StateSpace.Should().BeNull();
        sim.StateGraph.Should().BeNull();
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
