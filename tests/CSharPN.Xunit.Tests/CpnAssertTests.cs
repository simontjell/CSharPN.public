using System.Reflection;
using CSharPN.Analysis;
using CSharPN.Core;
using Xunit;
using Xunit.Sdk;

namespace CSharPN.Xunit.Tests;

/// <summary>Two philosophers who take their forks one at a time: deadlocks after TakeLeft, TakeLeft.</summary>
public sealed class Philosophers : CpnModel
{
    public readonly Place<int> Thinking, HasLeft, Eating, Forks;

    public Philosophers() : base("Philosophers")
    {
        Thinking = AddPlace("Thinking", Multiset.Of(1, 2));
        HasLeft  = AddPlace<int>("HasLeft");
        Eating   = AddPlace<int>("Eating");
        Forks    = AddPlace("Forks", Multiset.Of(1, 2));
        var p = new Var<int>("p");
        var f = new Var<int>("f");
        AddTransition("TakeLeft").Input(Thinking, p).Input(Forks, f).Guard(() => f.Val == p.Val).Output(HasLeft, p).Build();
        AddTransition("TakeRight").Input(HasLeft, p).Input(Forks, f).Guard(() => f.Val == p.Val % 2 + 1).Output(Eating, p).Build();
        AddTransition("Release").Input(Eating, p).Output(Thinking, p)
            .Output(Forks, () => Multiset.Of(p.Val, p.Val % 2 + 1)).Build();
    }
}

/// <summary>An unbounded counter.</summary>
public sealed class Counter : CpnModel
{
    public readonly Place<int> Value;

    public Counter() : base("Counter")
    {
        Value = AddPlace("Value", Multiset.Of(0));
        var n = new Var<int>("n");
        AddTransition("Inc").Input(Value, n).Output(Value, () => n.Val + 1).Build();
    }
}

public sealed class PhilosopherSpace : StateSpaceFixture<Philosophers>;

public sealed class CounterSpace : StateSpaceFixture<Counter>
{
    public static int Created;
    protected override StateSpaceOptions Options => new() { MaxStates = 10 };
    protected override Counter CreateModel() { Interlocked.Increment(ref Created); return new Counter(); }
}

public class Assertions(PhilosopherSpace fx) : IClassFixture<PhilosopherSpace>
{
    [Fact]
    public void A_failed_assertion_is_an_xunit_failure_carrying_the_counterexample()
    {
        var ex = Assert.Throws<CpnAssertException>(() => CpnAssert.NoDeadlocks(fx.Space));
        Assert.IsAssignableFrom<XunitException>(ex);
        Assert.Contains("Violated: no dead markings", ex.Message);
        Assert.Contains("TakeLeft", ex.Message);
        Assert.Contains("is a dead marking", ex.Message);
        Assert.Equal(["TakeLeft", "TakeLeft"], ex.Result.Counterexample!.TransitionNames);
    }

    [Fact]
    public void Passing_assertions_do_not_throw()
    {
        var m = fx.Model;
        CpnAssert.Complete(fx.Space);
        CpnAssert.Always(fx.Space, s => s.Marking(m.Eating).TotalCount <= 1, "at most one eats");
        CpnAssert.Bounded(fx.Space, m.Forks, 2);
        CpnAssert.CanOccur(fx.Space, "Release");
        CpnAssert.AlwaysReachable(fx.Space, s => s.IsDead);
        CpnAssert.Satisfies(fx.Space, Ctl.EF(Ctl.Dead));
        CpnAssert.NoDeadlocks(fx.Space, isFinal: s => s.Marking(m.HasLeft).TotalCount == 2);
        Assert.Equal(["TakeLeft", "TakeRight"], CpnAssert.Reachable(fx.Space, s => s.Marking(m.Eating).Any()).TransitionNames);
    }

    [Fact]
    public void Liveness_failures_show_a_lasso_or_a_dead_end()
    {
        var m = fx.Model;
        var ex = Assert.Throws<CpnAssertException>(() => CpnAssert.Eventually(fx.Space, s => s.Marking(m.Eating).Count(1) == 1, "P1 eats"));
        Assert.Equal(Verdict.Violated, ex.Result.Verdict);
        Assert.Throws<CpnAssertException>(() => CpnAssert.Live(fx.Space, "Release"));
        Assert.Throws<CpnAssertException>(() => CpnAssert.LeadsTo(fx.Space, s => s.Marking(m.HasLeft).Any(), s => s.Marking(m.Eating).Any()));
    }

    [Fact]
    public void Violated_returns_the_counterexample_and_fails_when_the_property_holds()
    {
        var trace = CpnAssert.Violated(fx.Space.NoDeadlocks());
        Assert.True(trace.EndsInDeadMarking);
        Assert.Throws<XunitException>(() => CpnAssert.Violated(fx.Space.Reachable(s => s.IsDead)));
    }

    [Fact]
    public void The_fixture_model_is_the_instance_the_state_space_was_generated_from()
    {
        Assert.Same(fx.Model, fx.Space.Model);
        Assert.Same(fx.Space, new PhilosopherSpace().Space);
    }
}

public class PartialStateSpaces(CounterSpace fx) : IClassFixture<CounterSpace>
{
    [Fact]
    public void Inconclusive_fails_by_default_and_passes_when_partial_results_are_allowed()
    {
        var m = fx.Model;
        var ex = Assert.Throws<CpnAssertException>(() => CpnAssert.Always(fx.Space, s => s.Marking(m.Value).Single() >= 0));
        Assert.Equal(Verdict.Inconclusive, ex.Result.Verdict);
        Assert.Contains("partial", ex.Message);

        CpnAssert.Always(fx.Space, s => s.Marking(m.Value).Single() >= 0, allowPartial: true);
    }

    [Fact]
    public void A_violation_in_a_partial_state_space_fails_even_when_partial_results_are_allowed()
    {
        var m = fx.Model;
        var ex = Assert.Throws<CpnAssertException>(
            () => CpnAssert.Always(fx.Space, s => s.Marking(m.Value).Single() < 5, allowPartial: true));
        Assert.Equal(5, ex.Result.Counterexample!.Steps.Count);
    }

    [Fact]
    public void Complete_fails_for_a_partial_state_space()
    {
        var ex = Assert.Throws<XunitException>(() => CpnAssert.Complete(fx.Space));
        Assert.Contains("MaxStates", ex.Message);
    }

    [Fact]
    public void The_state_space_is_generated_once_per_fixture_type()
    {
        _ = fx.Space;
        _ = new CounterSpace().Space;
        Assert.Equal(1, CounterSpace.Created);
    }
}

public class TheoryData
{
    private static IEnumerable<string> Names(DataAttribute attribute)
        => attribute.GetData(typeof(TheoryData).GetMethod(nameof(Names), BindingFlags.NonPublic | BindingFlags.Static)!)
                    .Select(row => (string)row[0]);

    [Fact]
    public void TransitionsOf_yields_one_row_per_transition()
    {
        Assert.Equal(["TakeLeft", "TakeRight", "Release"], Names(new TransitionsOfAttribute(typeof(Philosophers))));
        Assert.Equal(["TakeLeft", "TakeRight"], Names(new TransitionsOfAttribute(typeof(Philosophers)) { Except = ["Release"] }));
    }

    [Fact]
    public void PlacesOf_yields_one_row_per_place()
    {
        Assert.Equal(["Thinking", "HasLeft", "Eating", "Forks"], Names(new PlacesOfAttribute(typeof(Philosophers))));
        Assert.Equal("Forks", new Philosophers().Place("Forks").Name);
    }

    [Theory, TransitionsOf(typeof(Philosophers))]
    public void Theories_run_per_transition(string transition)
        => Assert.Contains(transition, new[] { "TakeLeft", "TakeRight", "Release" });
}
