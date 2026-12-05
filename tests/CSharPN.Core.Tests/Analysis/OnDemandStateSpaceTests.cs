using CSharPN.Analysis;
using CSharPN.Core;
using FluentAssertions;
using Xunit;

namespace CSharPN.Core.Tests.Analysis;

/// <summary>
/// A state space explored on demand (<see cref="StateSpace.Start"/> and
/// <see cref="StateSpace.Expand"/>): the same graph as <see cref="StateSpace.Generate"/>, one
/// node at a time. This is what the visualizer's state space view draws.
/// </summary>
public class OnDemandStateSpaceTests
{
    /// <summary>The graph as a set of "source marking --binding element--> target marking" lines.</summary>
    private static List<string> Shape(StateSpace space)
        => space.Arcs.Select(a => $"{a.Source.State} --{a}--> {a.Target.State}").Order().ToList();

    private static void ExpandAll(StateSpace space)
    {
        for (int i = 0; i < space.Nodes.Count; i++) space.Expand(space.Nodes[i]);
    }

    [Fact]
    public void A_started_state_space_holds_only_the_unexpanded_current_marking()
    {
        var model = new MutexNet();
        var space = StateSpace.Start(model);

        space.Nodes.Should().ContainSingle();
        space.Arcs.Should().BeEmpty();
        space.Initial.IsExpanded.Should().BeFalse();
        space.Initial.IsDead.Should().BeFalse("an unexpanded node is not known to be dead");
        space.IsComplete.Should().BeFalse();
        space.Initial.Marking(model.Idle).Equals(Multiset.Of(1, 2)).Should().BeTrue();
    }

    [Fact]
    public void Expanding_a_node_adds_its_successors_unexpanded()
    {
        var space = StateSpace.Start(new MutexNet());

        var added = space.Expand(space.Initial);

        added.Should().HaveCount(2);
        space.Initial.IsExpanded.Should().BeTrue();
        space.Initial.Outgoing.Should().HaveCount(2);
        added.Should().OnlyContain(n => !n.IsExpanded && n.Depth == 1);
        space.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void An_arc_to_a_marking_already_found_leads_to_its_node()
    {
        var space = StateSpace.Start(new MutexNet());
        var critical = space.Expand(space.Initial)[0];

        var added = space.Expand(critical);

        added.Should().BeEmpty("leaving the critical section gives the initial marking again");
        critical.Outgoing.Should().ContainSingle().Which.Target.Should().BeSameAs(space.Initial);
        space.Nodes.Should().HaveCount(3);
    }

    [Fact]
    public void Expanding_an_expanded_node_changes_nothing()
    {
        var space = StateSpace.Start(new MutexNet());
        space.Expand(space.Initial);

        space.Expand(space.Initial).Should().BeEmpty();

        space.Arcs.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(typeof(MutexNet))]
    [InlineData(typeof(NaivePhilosophers))]
    [InlineData(typeof(Ticker))]
    public void Expanding_every_node_gives_the_generated_state_space(Type modelType)
    {
        var generated = StateSpace.Generate((CpnModel)Activator.CreateInstance(modelType)!);
        var onDemand  = StateSpace.Start((CpnModel)Activator.CreateInstance(modelType)!);

        ExpandAll(onDemand);

        onDemand.IsComplete.Should().BeTrue();
        onDemand.Status.Should().Be("Full");
        onDemand.Nodes.Should().HaveCount(generated.Nodes.Count);
        Shape(onDemand).Should().Equal(Shape(generated));
        onDemand.DeadMarkings.Count().Should().Be(generated.DeadMarkings.Count());
    }

    [Fact]
    public void Expansion_leaves_the_model_in_the_marking_and_at_the_time_it_had()
    {
        var model = new Ticker();
        var before = model.GetState();
        var space = StateSpace.Start(model);

        ExpandAll(space);

        model.GetState().Should().Be(before);
    }

    [Fact]
    public void An_infinite_state_space_can_be_explored_as_far_as_wanted()
    {
        var space = StateSpace.Start(new CounterNet());

        var node = space.Initial;
        for (int i = 0; i < 5; i++) node = space.Expand(node).Single();

        space.Nodes.Should().HaveCount(6);
        node.Depth.Should().Be(5);
        space.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void A_node_of_another_state_space_is_rejected()
    {
        var a = StateSpace.Start(new MutexNet());
        var b = StateSpace.Start(new MutexNet());

        var act = () => a.Expand(b.Initial);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void An_untimed_hierarchical_model_is_not_timed()
    {
        var model = new HierarchicalCpnModel("Top");
        model.AddPlace("P", Multiset.Of(1));

        var space = StateSpace.Generate(model);

        space.IsTimed.Should().BeFalse();
        space.TimeEquivalence.Should().BeFalse();
    }
}
