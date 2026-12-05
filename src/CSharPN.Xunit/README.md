# CSharPN.Xunit

**State space analysis of [CSharPN](https://github.com/simontjell/CSharPN.public) Coloured Petri Net models, written as xUnit tests.**

`CSharPN.Core` generates the state space of a model (`CSharPN.Analysis.StateSpace`) and
checks behavioural properties on it. `CSharPN.Xunit` makes those checks read like unit tests:

* `StateSpaceFixture<TModel>` — a class fixture that generates the state space once and shares it.
* `CpnAssert` — assertions (`Always`, `Never`, `NoDeadlocks`, `LeadsTo`, `Eventually`, `Live`,
  `CanOccur`, `Satisfies` for CTL, …) that fail with a shortest counterexample trace.
* `[TransitionsOf(typeof(M))]`, `[PlacesOf(typeof(M))]` — theory data with one test case per
  transition or place of a model.

```csharp
public sealed class LockSpace : StateSpaceFixture<FencedLeaseLock> { }

public class LockProperties(LockSpace fx) : IClassFixture<LockSpace>
{
    [Fact]
    public void Storage_never_accepts_a_stale_write() =>
        CpnAssert.AlwaysOnArcs(fx.Space,
            a => a.Target.Marking(fx.Model.Storage).Single().Fence >=
                 a.Source.Marking(fx.Model.Storage).Single().Fence,
            "the fence of the storage never decreases");

    [Theory, TransitionsOf(typeof(FencedLeaseLock))]
    public void No_transition_is_dead(string transition) =>
        CpnAssert.CanOccur(fx.Space, transition);
}
```

## Install

```bash
dotnet add package CSharPN.Xunit
```

Targets xUnit v2 (2.6.3 or later).
