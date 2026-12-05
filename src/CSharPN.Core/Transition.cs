using System.Runtime.CompilerServices;

namespace CSharPN.Core;

// ── BindingSnapshot ───────────────────────────────────────────────────────────

/// <summary>
/// A <b>binding</b> <c>b ∈ B(t)</c> of a transition: a function that maps every variable
/// <c>v ∈ Var(t)</c> to a value <c>b(v) ∈ Type[v]</c> (Jensen &amp; Kristensen 2009,
/// Definition 4.3 (4)). Together with <see cref="Transition"/> it forms a
/// <b>binding element</b> <c>(t, b)</c> (Definition 4.3 (5)).
/// Returned by <see cref="Transition.GetEnabledBindings()"/>; passed to
/// <see cref="Transition.Fire"/> to let the binding element occur.
/// </summary>
public sealed class BindingSnapshot : IEquatable<BindingSnapshot>
{
    /// <summary>The transition <c>t</c> this binding belongs to.</summary>
    public Transition Transition { get; }

    /// <summary>Named variable values for display and inspection (name → value).</summary>
    public IReadOnlyDictionary<string, object> Values { get; }

    private readonly List<(IVar var, object value)> _bindings;

    internal BindingSnapshot(Transition transition, List<(IVar var, object value)> bindings)
    {
        Transition = transition;
        _bindings  = bindings;

        Values = bindings.ToDictionary(b => b.var.Name, b => b.value);
    }

    /// <summary>The value this binding assigns to <paramref name="variable"/>.</summary>
    /// <exception cref="KeyNotFoundException">The variable is not in <c>Var(t)</c>.</exception>
    public T Get<T>(Var<T> variable) where T : notnull
    {
        foreach (var (v, val) in _bindings)
            if (ReferenceEquals(v, variable)) return (T)val;
        throw new KeyNotFoundException(
            $"Variable '{variable.Name}' is not a variable of transition '{Transition.Name}'.");
    }

    /// <summary>The value this binding assigns to the variable named <paramref name="name"/>.</summary>
    /// <exception cref="KeyNotFoundException">No variable of that name is in <c>Var(t)</c>.</exception>
    public T Get<T>(string name) => (T)Values[name];

    /// <summary>Re-applies all variable bindings (makes <c>b</c> the current binding).</summary>
    internal void ApplyBindings()
    {
        foreach (var (v, val) in _bindings) v.BindObject(val);
    }

    /// <summary>Clears all variable bindings.</summary>
    internal void ClearBindings()
    {
        foreach (var (v, _) in _bindings) v.Unbind();
    }

    /// <summary>Two snapshots are equal when they are bindings of the same transition assigning the same values.</summary>
    public bool Equals(BindingSnapshot? other)
    {
        if (other is null) return false;
        if (!ReferenceEquals(Transition, other.Transition)) return false;
        if (_bindings.Count != other._bindings.Count) return false;
        for (int i = 0; i < _bindings.Count; i++)
        {
            if (!ReferenceEquals(_bindings[i].var, other._bindings[i].var)) return false;
            if (!Equals(_bindings[i].value, other._bindings[i].value)) return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as BindingSnapshot);

    public override int GetHashCode()
    {
        int hash = RuntimeHelpers.GetHashCode(Transition);
        foreach (var (v, val) in _bindings)
            hash = HashCode.Combine(hash, RuntimeHelpers.GetHashCode(v), val);
        return hash;
    }

    /// <summary>Human-readable representation, e.g. <c>p=Phil(1), f1=1, f2=2</c>.</summary>
    public override string ToString() =>
        Values.Count == 0
            ? "(ε)"
            : string.Join(", ", Values.Select(kvp => $"{kvp.Key}={kvp.Value}"));
}

// ── Transition ────────────────────────────────────────────────────────────────

/// <summary>
/// A CPN transition <c>t ∈ T</c> with its guard <c>G(t)</c>, its input arcs
/// (<c>E(p,t)</c>), its output arcs (<c>E(t,p)</c>) and its variables <c>Var(t)</c>.
/// Created exclusively via <see cref="TransitionBuilder"/>.
/// </summary>
/// <remarks>
/// <para>
/// The semantics implemented here follows Jensen &amp; Kristensen, <i>Coloured Petri Nets:
/// Modelling and Validation of Concurrent Systems</i> (2009), Chapter 4, and — for timed
/// places — Chapter 10. Each method names the definition it implements. See
/// <c>SEMANTICS.md</c> for the complete mapping.
/// </para>
/// <para>
/// Multiple input arcs from the same place are allowed; as in CPN Tools their arc expressions
/// are summed: <c>E(p,t) = Σ_{a ∈ A(p,t)} E(a)</c>.
/// </para>
/// </remarks>
public sealed class Transition
{
    private static readonly ReferenceEqualityComparer Ref = ReferenceEqualityComparer.Instance;

    private readonly List<IInputArc>     _inputArcs;
    private readonly List<IInputArc>     _patternArcs;    // input arcs that bind variables
    private readonly List<IOutputArc>    _outputArcs;
    private readonly Func<bool>?         _guard;
    private readonly Func<int>?          _delay;          // time delay inscription @+d
    private readonly Func<CpnTime>       _clock;          // the global clock of the model
    private readonly IReadOnlyList<IVar> _variables;      // Var(t)
    private readonly IReadOnlyList<IVar> _freeVariables;  // Var(t) minus the variables bound by input arcs

    public string Name { get; }

    /// <summary>
    /// Text representation of the guard for display, e.g. "[n &lt; 10]".
    /// Empty when there is no guard.
    /// </summary>
    public string GuardLabel { get; }

    internal Transition(
        string               name,
        List<IInputArc>      inputArcs,
        List<IOutputArc>     outputArcs,
        Func<bool>?          guard,
        string?              guardLabel,
        IReadOnlyList<IVar>  variables,
        IReadOnlyList<IVar>  freeVariables,
        Func<int>?           delay,
        Func<CpnTime>        clock)
    {
        _delay         = delay;
        _clock         = clock;
        Name           = name;
        _inputArcs     = inputArcs;
        _patternArcs   = inputArcs.Where(a => a.Variable is not null).ToList();
        _outputArcs    = outputArcs;
        _guard         = guard;
        GuardLabel     = guardLabel ?? "";
        _variables     = variables;
        _freeVariables = freeVariables;
    }

    // ── Var(t) — Definition 4.3 (3) ───────────────────────────────────────────

    /// <summary>The variables <c>Var(t)</c> of this transition.</summary>
    internal IEnumerable<IVar> Variables => _variables;

    /// <summary>Names of the variables <c>Var(t)</c> of this transition.</summary>
    public IReadOnlyList<string> VariableNames => _variables.Select(v => v.Name).ToList();

    /// <summary>
    /// Names of the <em>free</em> variables of this transition: variables in <c>Var(t)</c> that no
    /// input arc binds and which are therefore bound by enumerating their colour set.
    /// </summary>
    public IReadOnlyList<string> FreeVariableNames => _freeVariables.Select(v => v.Name).ToList();

    // ── Enabled binding elements ──────────────────────────────────────────────

    /// <summary>
    /// Returns every binding <c>b ∈ B(t)</c> such that the step <c>1`(t,b)</c> is enabled in the
    /// current marking (Definition 4.4). The list is fully materialised before returning, so
    /// place markings and variable states are consistent throughout.
    /// </summary>
    /// <remarks>
    /// Candidate bindings are generated the way CPN Tools binds variables: pattern input arcs
    /// propose values from the tokens on their place (with unification when a variable occurs
    /// on several arcs, and with the tokens demanded by earlier arcs already subtracted), and
    /// free variables range over their colour set. Every candidate is then checked against the
    /// enabling rule itself, so expression arcs and the guard are evaluated under a complete
    /// binding regardless of the order in which arcs were declared.
    /// </remarks>
    public IReadOnlyList<BindingSnapshot> GetEnabledBindings() => GetEnabledBindings(int.MaxValue);

    /// <summary>
    /// Returns at most <paramref name="max"/> enabled bindings, abandoning the search as
    /// soon as that many have been found. Use <c>max: 1</c> to ask "is this transition
    /// enabled, and with which binding?" without enumerating every binding.
    /// </summary>
    public IReadOnlyList<BindingSnapshot> GetEnabledBindings(int max)
    {
        if (max < 1) throw new ArgumentOutOfRangeException(nameof(max), "Must be at least 1.");
        var marking = SnapshotMarking();
        var clock   = _clock();
        var results = new List<BindingSnapshot>();
        EnumeratePatternArcs(0, new Dictionary<IPlace, object>(marking, Ref), clock, () =>
        {
            // Definition 4.4 for the step 1`(t,b): G(t)⟨b⟩ ∧ ∀p: E(p,t)⟨b⟩ ≤ M(p).
            if (EvaluateGuard() && TryConsumeAll(marking) is not null)
                results.Add(CaptureSnapshot());
            return results.Count >= max;
        });
        return results;
    }

    /// <summary>
    /// Is the binding element <c>(t, b)</c> enabled in the <em>current</em> marking?
    /// (Definition 4.4 with <c>Y = 1`(t,b)</c>.) Use this to re-validate a snapshot
    /// obtained earlier.
    /// </summary>
    public bool IsEnabled(BindingSnapshot binding)
        => StepRule.TryCompute([Owned(binding)], produce: false) is not null;

    // ── The parts of Definitions 4.4 and 4.5 that belong to one binding element ──
    // All three are evaluated in the currently applied binding; StepRule combines them.

    /// <summary><c>G(t)⟨b⟩</c> — the guard evaluated in the current binding (true when there is no guard).</summary>
    internal bool EvaluateGuard()
    {
        if (_guard is null) return true;
        return Evaluate(() =>
        {
            bool result = GuardScope.Evaluate(_guard, out var readPlace);
            if (readPlace is not null)
                throw new InvalidOperationException(
                    $"Transition '{Name}': the guard read the marking of place \"{readPlace.Name}\" " +
                    $"(through a method call, which the build-time check cannot see). {GuardRule.Requirement}");
            return result;
        }, "the guard");
    }

    /// <summary>
    /// Checks <c>∀p: E(p,t)⟨b⟩ ≤ M(p)</c> by folding every input arc's demand over
    /// <paramref name="marking"/>: each arc removes <c>E(a)⟨b⟩</c> from what is left of its
    /// place. Summing the arc expressions of all arcs from <c>p</c> to <c>t</c> and comparing
    /// with <c>M(p)</c> is exactly this fold. Returns the marking after removal, i.e.
    /// <c>M(p) − E(p,t)⟨b⟩</c> per place, or <see langword="null"/> when some place lacks tokens.
    /// Places not present in <paramref name="marking"/> are read from the model, so a caller
    /// may fold several binding elements (a step) through the same dictionary.
    /// </summary>
    internal Dictionary<IPlace, object>? TryConsumeAll(Dictionary<IPlace, object> marking)
    {
        var remaining = new Dictionary<IPlace, object>(marking, Ref);
        var clock     = _clock();
        foreach (var arc in _inputArcs)
        {
            if (!remaining.TryGetValue(arc.Place, out var available))
                available = arc.Place.GetMarkingObject();

            var after = Evaluate(() => arc.TryConsume(available, clock), $"the input arc from '{arc.Place.Name}'");
            if (after is null) return null;
            remaining[arc.Place] = after;
        }
        return remaining;
    }

    /// <summary>
    /// <c>E(t,p)⟨b⟩</c> for every output arc, evaluated in the current binding.
    /// Nothing is written to the places. The transition's time delay is evaluated once per
    /// occurrence, so every timed output arc sees the same delay.
    /// </summary>
    internal List<(IPlaceInternal place, object tokens)> Produce()
    {
        var clock = _clock();
        var delay = _delay is null ? 0 : Evaluate(_delay, "the time delay");
        var produced = new List<(IPlaceInternal, object)>(_outputArcs.Count);
        foreach (var arc in _outputArcs)
            produced.Add((arc.Place, Evaluate(() => arc.Produce(clock, delay), $"the output arc to '{arc.Place.Name}'")));
        return produced;
    }

    // ── Candidate generation (binding inference) ──────────────────────────────

    /// <summary>
    /// Depth-first enumeration over the pattern arcs. Arc <c>i</c> either binds its variable to
    /// each colour still available on its place after arcs <c>0..i-1</c>, or — when an earlier
    /// arc already bound the variable — demands that value (unification). Calls
    /// <paramref name="onCandidate"/> once per candidate binding, with the variables bound;
    /// returns true when the callback stopped the enumeration.
    /// </summary>
    /// <remarks>
    /// Subtracting each pattern arc's demand while descending only prunes: a candidate that
    /// survives is still checked against the enabling rule in full, and a binding that is
    /// enabled is never pruned, because its pattern arcs alone demand no more than the marking.
    /// </remarks>
    private bool EnumeratePatternArcs(int i, Dictionary<IPlace, object> remaining, CpnTime clock, Func<bool> onCandidate)
    {
        if (i == _patternArcs.Count)
            return EnumerateFreeVariables(0, onCandidate);

        var arc  = _patternArcs[i];
        var v    = arc.Variable!;
        var prev = remaining[arc.Place];

        bool Descend()
        {
            var after = arc.TryConsume(prev, clock);
            if (after is null) return false;
            remaining[arc.Place] = after;
            try { return EnumeratePatternArcs(i + 1, remaining, clock, onCandidate); }
            finally { remaining[arc.Place] = prev; }
        }

        if (v.IsBound) return Descend();

        foreach (var value in arc.Candidates(prev, clock))
        {
            v.BindObject(value);
            bool stop;
            try { stop = Descend(); }
            finally { v.Unbind(); }
            if (stop) return true;
        }
        return false;
    }

    /// <summary>
    /// A free variable is bound to every value of its colour set in turn (CPN Tools: a variable
    /// that occurs only on output arcs / in the guard is bound to an arbitrary value of its
    /// small colour set; Definition 4.3 (4) allows any <c>b(v) ∈ Type[v]</c>).
    /// </summary>
    private bool EnumerateFreeVariables(int j, Func<bool> onCandidate)
    {
        if (j == _freeVariables.Count)
            return onCandidate();

        var v = _freeVariables[j];
        foreach (var value in v.DomainObjects!)
        {
            v.BindObject(value);
            bool stop;
            try { stop = EnumerateFreeVariables(j + 1, onCandidate); }
            finally { v.Unbind(); }
            if (stop) return true;
        }
        return false;
    }

    private BindingSnapshot CaptureSnapshot()
    {
        var bindings = new List<(IVar, object)>(_variables.Count);
        foreach (var v in _variables)
            bindings.Add((v, v.GetValue()));
        return new BindingSnapshot(this, bindings);
    }

    // ── Definition 4.5: occurrence of the step 1`(t,b) ────────────────────────

    /// <summary>
    /// Lets the binding element <c>(t, b)</c> occur: for every place
    /// <c>M₂(p) = (M₁(p) − E(p,t)⟨b⟩) + E(t,p)⟨b⟩</c>.
    /// All arc expressions are evaluated before any place is modified, so the
    /// occurrence is atomic.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The binding element is no longer enabled in the current marking (stale snapshot).
    /// </exception>
    public void Fire(BindingSnapshot binding)
        => StepRule.Apply(StepRule.TryCompute([Owned(binding)], produce: true)
            ?? throw new InvalidOperationException(
                $"Binding element ({Name}, <{binding}>) is not enabled in the current marking."));

    // ── Helpers ───────────────────────────────────────────────────────────────

    private Dictionary<IPlace, object> SnapshotMarking()
    {
        var marking = new Dictionary<IPlace, object>(Ref);
        foreach (var arc in _inputArcs)
            marking.TryAdd(arc.Place, arc.Place.GetMarkingObject());
        return marking;
    }

    private BindingSnapshot Owned(BindingSnapshot binding)
        => ReferenceEquals(binding.Transition, this)
            ? binding
            : throw new ArgumentException("Binding belongs to a different transition.", nameof(binding));

    /// <summary>
    /// Evaluates an inscription and turns an <see cref="UnboundVariableException"/> into the
    /// error a CPN Tools user expects ("variable cannot be bound"), naming the transition.
    /// </summary>
    private TResult Evaluate<TResult>(Func<TResult> inscription, string where)
    {
        try
        {
            return inscription();
        }
        catch (UnboundVariableException ex)
        {
            throw new InvalidOperationException(
                $"Transition '{Name}': the variable '{ex.VariableName}' is used in {where} but is not bound " +
                "by any input arc of the transition (CPN Tools: \"variable cannot be bound\"). " +
                "Bind it on an input arc, or declare it as a free variable with .Free(var) and give the " +
                "Var a Domain so its colour set can be enumerated.", ex);
        }
    }

    public override string ToString() => $"Transition(\"{Name}\")";

    // ── Arc views for visualization / tooling ─────────────────────────────────

    /// <summary>Returns all input and output arc descriptions (for visualization).</summary>
    public IReadOnlyList<ArcView> GetArcViews() =>
        _inputArcs .Select(a => new ArcView(a.Place, ArcDirection.Input,  a.Inscription))
        .Concat(
         _outputArcs.Select(a => new ArcView(a.Place, ArcDirection.Output, a.Inscription)))
        .ToList();
}

// ── ArcView ───────────────────────────────────────────────────────────────────

/// <summary>Direction of an arc relative to its transition.</summary>
public enum ArcDirection { Input, Output }

/// <summary>Lightweight description of one arc for visualization and tooling.</summary>
public sealed record ArcView(IPlace Place, ArcDirection Direction, string Inscription = "");
