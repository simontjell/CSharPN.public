# CSharPN semantics — mapping to Jensen & Kristensen

This document states precisely which semantics `CSharPN.Core` implements and where
each rule lives in the code, so that the definitions in

* Kurt Jensen and Lars M. Kristensen, *Coloured Petri Nets: Modelling and Validation of
  Concurrent Systems*, Springer 2009 (chapters 2, 4 and 10), and
* the binding rules of **CPN Tools** (variables, arc inscriptions, guards)

can be read side by side with the C# implementation. The tests in
`tests/CSharPN.Core.Tests/SemanticsTests.cs` are organised after the same sections and
use the book's simple protocol (`examples/ClassicExamples/SimpleProtocol.cs`) as their
running example.

## 1. The net (Definition 4.2)

| Book | CSharPN |
|---|---|
| `P` places, `C(p)` colour set | `Place<T>`; the colour set is the C# type `T` |
| `T` transitions | `Transition`, built by `TransitionBuilder` |
| `A ⊆ P×T ∪ T×P` arcs, `E(a)` arc expressions | `Input(...)` / `Output(...)` calls on the builder; each call is one arc |
| `V` variables, `Type[v]` | `Var<T>`; `T` is `Type[v]`, `Var<T>.Domain` enumerates it when possible |
| `G(t)` guard | `Guard(...)`; absent guard ≡ `true` |
| `I(p)` initial marking | `Place<T>.InitialMarking` |

The formal definition allows at most one arc per direction between a place and a
transition. CPN Tools allows several, with the meaning `E(p,t) = Σ_{a ∈ A(p,t)} E(a)`.
CSharPN follows CPN Tools: several input arcs from the same place sum their demands
(`Transition.TryConsumeAll` folds every arc through the remaining marking of its place).

### Arc inscriptions

| CPN Tools inscription | CSharPN | Binds variables? |
|---|---|---|
| `x`, `n`x` | `Input(place, x)`, `Input(place, x, count: n)` | yes (pattern arc) |
| `f(x, y)`, `if … then … else empty`, `2`x ++ 1`y` | `Input(place, () => …)` (single token or `Multiset<T>`) | no |
| output `expr` | `Output(place, …)` | no |
| the same on a timed place | `TimedInput(place, …)`, `TimedOutput(place, …)` | as above |
| output `expr @+ d` | `TimedOutput(place, …, d)` | no |
| transition delay `@+d` | `.Delay(d)` | — |

Inscriptions are C# expression trees. The builder reads them without evaluating them
(`TransitionBuilder.Inspect`): `VarCollector` finds the variables they use and
`InscriptionFormatter` derives the text shown on the net. An inscription that cannot be an
expression tree has an overload taking a plain delegate and an explicit label.

CSharPN cannot invert C# expressions, so structured patterns (`(n, d)`, `SOME x`,
`x::xs`) and guard equalities (`[x = 2*y]`) do not bind variables. This is the one
deliberate restriction relative to CPN Tools, and the model author is told about it by a
build-time error rather than by silently different behaviour (see §3).

A colour set is a C# type with value equality (a value type, an enum, a record, a string,
or a class defining its own equality); `Place<T>` rejects a type that compares by reference,
because two tokens with the same contents would then be different colours. Place names and
transition names are unique within a model: they identify the places of a marking and the
transitions of binding elements.

## 2. Markings, variables, bindings, steps (Definition 4.3)

| Book | CSharPN |
|---|---|
| (1) marking `M(p) ∈ C(p)_MS` | `Place<T>.Marking : Multiset<T>` |
| (2) `M₀(p) = I(p)` | `CpnModel.Reset()` |
| (3) `Var(t)` = free variables of `G(t)` and of all arc expressions of `t` | `Transition.Variables` (public: `VariableNames`), computed in `TransitionBuilder.Build()` |
| (4) binding `b : Var(t) → values`, `b(v) ∈ Type[v]`, set `B(t)` | `BindingSnapshot` — one `(Var, value)` pair per `v ∈ Var(t)` |
| (5) binding element `(t, b)`, `BE(t)` | `BindingSnapshot` with its `Transition` |
| (6) step `Y ∈ BE_MS`, non-empty finite multiset | `IReadOnlyList<BindingSnapshot>` in which an element may repeat |

`Var(t)` is the union of

1. the variables bound by pattern input arcs, in arc order;
2. the variables used by every other inscription — input and output arc expressions, the
   guard, time delays — found by `VarCollector` without evaluating the expression;
3. the variables declared with `.Free(var)` — needed only for inscriptions given as plain
   delegates, which cannot be inspected.

Variables in 2–3 that no pattern arc binds are **free variables**. They are bound exactly as
CPN Tools binds a variable that no input arc pattern binds: every value of the colour set
gives a separate binding element (`Transition.EnumerateFreeVariables`). `Var<bool>` and enum
variables get their colour set automatically; other types need `new Var<T>(name, domain)`.
The domain is a set: a repeated value counts once.

Bindings are functions on **variables**, not on token instances: two identical tokens on
a place produce one binding, and on a timed place two tokens with the same colour but
different time stamps produce one binding (a variable never holds a time stamp, §6).

## 3. Binding inference (the CPN Tools rules)

`Transition.GetEnabledBindings()` generates candidate bindings and then checks each one
against the enabling rule. Candidate generation (`Transition.EnumeratePatternArcs`) is a
depth-first search:

```
EnumeratePatternArcs(i):
    if i = |patternArcs|: EnumerateFreeVariables(0); return
    arc = patternArcs[i]
    for each colour c with enough (ready) tokens left on arc.Place:
        if arc.var is already bound:      -- unification: same variable on several arcs
            c must equal the bound value
        bind arc.var := c; subtract arc's demand from the remaining marking of arc.Place
        EnumeratePatternArcs(i + 1)
        unbind; restore

EnumerateFreeVariables(j):
    if j = |freeVariables|: candidate found → check Definition 4.4
    for each value v in Domain(freeVariables[j]): bind; EnumerateFreeVariables(j + 1); unbind
```

Consequences a CPN Tools user relies on, and which are tested:

* **Arc order is irrelevant.** Expression arcs and the guard are evaluated only under a
  complete binding, so `Input(P, () => x.Val + 1)` may be declared before `Input(P, x)`.
* **Unification.** A variable on several input arcs (also mixed timed/untimed) takes the
  same value on all of them, with each arc's multiplicity respected.
* **Free variables** of small colour sets are enumerated; a free variable whose colour set
  cannot be enumerated is rejected in `Build()` with CPN Tools' wording
  *"variable cannot be bound"*.
* The same holds for a variable of an *input* arc expression that no pattern arc binds:
  `Input(P, () => y.Val + 1)` alone is rejected in `Build()` unless `y` has a small colour set.
* A variable that is read inside a plain delegate but is neither bound nor declared raises an
  `InvalidOperationException` naming the transition and the remedy (`.Free(var)`), instead of
  a bare "not bound" error.

The descent subtracts each pattern arc's demand from what is left of its place. This only
prunes: every surviving candidate is checked against Definition 4.4 in full, and an enabled
binding is never pruned, because its pattern arcs alone demand no more than the marking.

### Guards may not read state

A guard is a function of the binding only. CPN Tools forbids guards that depend on
reference variables; CSharPN enforces the same rule when the transition is built
(`GuardRule`): a guard expression may read the transition's variables and constants of the
net (value types, strings, static members), but not a place, the model or any other object
that could carry state. A read hidden inside a method the guard calls is caught at runtime
when `GuardScope.Strict` is on. A transition has one guard; a second `Guard(...)` call is an
error rather than a silent replacement. Without this rule two binding elements could both be enabled
although the occurrence of one must disable the other, breaking Definition 4.4 for steps.

## 4. Enabling (Definition 4.4)

> A step `Y` is enabled in `M` iff (1) `∀(t,b) ∈ Y: G(t)⟨b⟩` and
> (2) `∀p ∈ P: Σ_{(t,b)∈Y} E(p,t)⟨b⟩ ≤ M(p)`.

Both definitions are implemented once, for steps, in `StepRule`; a single binding element is
the step `1`(t,b)`.

| Rule | CSharPN |
|---|---|
| a step `Y` | `StepRule.TryCompute(Y)`: every element's guard, and every element's demand subtracted cumulatively from one shared remaining marking |
| `Y = 1`(t,b)` | `Transition.IsEnabled(binding)` = `StepRule.TryCompute([b])` |
| arbitrary step | `CpnModel.IsEnabled(step)` |
| `G(t)⟨b⟩` | `Transition.EvaluateGuard` |
| `E(p,t)⟨b⟩ ≤ M(p)` | `Transition.TryConsumeAll`: each arc's `IInputArc.TryConsume` removes `E(a)⟨b⟩` from what is left of `M(p)`; success for all arcs ⇔ the sum is ≤ `M(p)` |

*Concurrently enabled* binding elements are those whose step is enabled; a binding element
is concurrently enabled with itself when the step containing it twice is enabled
(Section 2.2 of the book: `SP` and `TP+` in `M₁`; `TP+` and `TP−` are in conflict).

## 5. Occurrence (Definition 4.5)

> `M₂(p) = (M₁(p) − Σ_{(t,b)∈Y} E(p,t)⟨b⟩) + Σ_{(t,b)∈Y} E(t,p)⟨b⟩`

| Rule | CSharPN |
|---|---|
| `Y = 1`(t,b)` | `Transition.Fire(binding)` |
| arbitrary step | `CpnModel.Occur(step)` |

Both are `StepRule.Apply(StepRule.TryCompute(Y))`: every guard, every input demand
(`TryConsumeAll`) and every output expression (`Transition.Produce`, `IOutputArc.Produce`) is
evaluated **before** any place is written, so an occurrence is atomic and a stale snapshot is
rejected rather than half-applied. `Occur` of a step has the same effect as the sequential
occurrence of its elements in any order.

## 6. Timed CPN (Chapter 10)

A timed place has colour set `T` and holds a timed multiset; in C# it is a
`Place<Timed<T>>`. Its arcs are `TimedInput` / `TimedOutput`, whose inscriptions range over
`T`: **an arc expression on a timed place denotes colours, never time stamps**. The generic
`Input` / `Output` are rejected on a timed place when the transition is declared, because a
variable or expression over `Timed<T>` would let a binding depend on a time stamp and make
enabling depend on the order of arcs — the "ready token of colour `c`" taken by one arc
could be the very token another arc names.

| Book / CPN Tools | CSharPN |
|---|---|
| timed multiset, token `c@t` | `Multiset<Timed<T>>`, `Timed<T>(Value, ReadyAt)` |
| global clock; a state is a timed marking and the clock | `TimedCpnModel.GlobalClock`; `CpnState.Clock`; `Reset()` restores `M₀` at time 0 |
| a binding element is enabled at time `τ` iff it is *colour enabled* and *ready*: the needed tokens have time stamps `≤ τ` | `TimedAccess<T>.Colours` / `Remove` — the `ITokenAccess` every arc on a timed place goes through |
| which tokens of a colour are removed | the ready tokens with the **smallest time stamps** (`TimedAccess<T>.Remove`) — see the note below |
| time stamp of a produced token = clock + transition delay + arc delay | `TimedOutputArc.Produce`; `.Delay(d)` and `TimedOutput(…, d)`; the transition delay is evaluated once per occurrence; a negative total is rejected |
| the clock advances to the earliest time at which some binding element is enabled | `CpnSimulator` (`EnabledAfterAdvancing`) via `TimedCpnModel.GetNextReadyTime`; if nothing ever becomes enabled the clock is left alone |
| concurrency and conflict at the same model time | `CpnModel.IsEnabled(step)` / `Occur(step)` |

Since every demand on a timed place is a demand for colours, a step is enabled iff for every
colour the place holds at least as many ready tokens as the step demands — independent of the
order of arcs and of binding elements. Which of several ready tokens of a colour is removed
does not affect what is enabled afterwards (a ready token stays ready; the clock never runs
backwards); it only decides which time stamps remain in the marking, i.e. state identity.

Time is a property of the model, not of the simulator: `CpnSimulator` advances the clock of a
`TimedCpnModel`; `TimedCpnSimulator` only adds a time limit (`MaxTime`: nothing occurs at or
after it, and the clock is not advanced to a time at which nothing was allowed to occur).

Not implemented: input-arc time inscriptions (`x @+ d` on an input arc, CPN Tools'
pre-emption) and real-valued time.

## 7. Hierarchical CPN (Chapters 5–6)

Sub-pages are flattened into the parent model (`HierarchicalCpnModel.AddSubPage`): port
places are the socket places themselves, and every page transition becomes an ordinary
transition of the parent, enabled against the parent's clock. Hence the rules above apply
unchanged to hierarchical models; `IsEnabled`/`Occur` accept steps that mix transitions from
different pages. Each instance of a page is its own page object, and since place and
transition names are unique within the flattened model, instances must name their nodes
apart.

A port has a type, as in CPN Tools: the page may only take tokens from an `In` port and only
add tokens to an `Out` port; an `InOut` port can be used both ways. `AddSubPage` rejects a
page whose arcs go against the type of a port (`CpnPage.CheckPortDirections`). The type says
nothing about the parent's side of the socket.

## 8. Known differences from CPN Tools

* No pattern inversion: structured patterns and guard equalities do not bind variables.
* Variable **names** are unique per transition across distinct `Var` instances; a `Var` is
  named after the C# symbol holding it.
* Timed places: inscriptions cannot see or set time stamps (no `Timed<T>` variables, no
  absolute time stamps on output arcs); initial markings are the only place time stamps are
  written.
* The simulator picks uniformly among all enabled binding elements of all transitions;
  CPN Tools first picks a transition, then a binding.
