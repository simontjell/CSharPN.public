namespace CSharPN.Core;

// ── CpnState ──────────────────────────────────────────────────────────────────

/// <summary>
/// An immutable snapshot of the state of a model: the marking of every place and, for a
/// timed model, the value of the global clock (Jensen &amp; Kristensen 2009, Chapter 10: the
/// state of a timed CPN is a timed marking together with the clock).
/// Used for state-space exploration and for restoring a model to a prior state.
/// </summary>
/// <remarks>
/// Places are identified by name, which is unique within a model, so the states of two
/// instances of the same model class can be compared.
/// </remarks>
public sealed class CpnState : IEquatable<CpnState>
{
    internal readonly IReadOnlyDictionary<IPlace, object> Markings;

    /// <summary>The global clock of a timed model; <see langword="null"/> for an untimed model.</summary>
    public CpnTime? Clock { get; }

    internal CpnState(IReadOnlyDictionary<IPlace, object> markings, CpnTime? clock = null)
    {
        Markings = markings;
        Clock    = clock;
    }

    internal CpnState WithClock(CpnTime clock) => new(Markings, clock);

    public bool Equals(CpnState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (Clock != other.Clock || Markings.Count != other.Markings.Count) return false;

        var otherByName = other.Markings.ToDictionary(k => k.Key.Name, k => k.Value);
        foreach (var kvp in Markings)
            if (!otherByName.TryGetValue(kvp.Key.Name, out var v) || !kvp.Value.Equals(v))
                return false;
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as CpnState);

    /// <summary>
    /// The marking of <paramref name="place"/> in this state, typed by the place's colour set.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The place does not belong to the model the state was taken from.</exception>
    public Multiset<T> Marking<T>(Place<T> place) where T : notnull
        => (Multiset<T>)MarkingOf(place);

    /// <summary>The marking of <paramref name="place"/> as a boxed <see cref="Multiset{T}"/>.</summary>
    internal object MarkingOf(IPlace place)
    {
        if (Markings.TryGetValue(place, out var m)) return m;
        // A place of another instance of the same model: fall back to the name.
        foreach (var kvp in Markings)
            if (kvp.Key.Name == place.Name) return kvp.Value;
        throw new KeyNotFoundException($"The state has no place named '{place.Name}'.");
    }

    public override int GetHashCode()
    {
        int hash = Clock.GetHashCode();
        foreach (var kvp in Markings)
            hash ^= HashCode.Combine(kvp.Key.Name, kvp.Value.GetHashCode());
        return hash;
    }

    /// <summary>Compact textual representation of all place markings (and the clock, when timed).</summary>
    public override string ToString()
    {
        var parts = Markings
            .OrderBy(k => k.Key.Name, StringComparer.Ordinal)
            .Select(k => $"{k.Key.Name}: {k.Value}");
        var marking = "{" + string.Join(", ", parts) + "}";
        return Clock is { } clock ? $"{marking} {clock}" : marking;
    }
}

// ── CpnModel ──────────────────────────────────────────────────────────────────

/// <summary>
/// Base class for all CPN models. Derive from this class and define places and
/// transitions in the constructor.
/// </summary>
/// <example>
/// <code>
/// public class MyNet : CpnModel
/// {
///     public readonly Place&lt;int&gt; Tokens;
///
///     public MyNet()
///     {
///         Tokens = AddPlace("Tokens", Multiset.Of(1, 2, 3));
///         var x = new Var&lt;int&gt;("x");
///         AddTransition("Consume")
///             .Input(Tokens, x)
///             .Guard(() => x.Val > 1)
///             .Build();
///     }
/// }
/// </code>
/// </example>
public abstract class CpnModel
{
    private readonly List<IPlace> _places = [];
    private readonly List<Transition> _transitions = [];

    /// <summary>The model's display name (defaults to the class name).</summary>
    public string Name { get; }

    /// <summary>
    /// Lock that serialises binding enumeration and firing on this model. Variable bindings
    /// and place markings are shared mutable state, so two drivers of one model (say an HTTP
    /// host and an interactive visualizer) must hold this lock around each
    /// enumerate-then-fire unit. <see cref="CpnSimulator"/> does so for its own operations.
    /// </summary>
    public object SyncRoot { get; } = new();

    protected CpnModel(string? name = null)
    {
        Name = name ?? GetType().Name;
    }

    // ── Registration (called from constructors of derived classes) ─────────────

    /// <summary>Creates and registers a new place with an optional initial marking.</summary>
    protected Place<T> AddPlace<T>(string name, Multiset<T>? initial = null) where T : notnull
    {
        var place = new Place<T>(name ?? Pluralize<T>(), initial);
        InjectPlace(place);
        return place;
    }

    protected Place<T> AddPlace<T>(T initial) where T : notnull
        => AddPlace<T>(Multiset.Of(initial));

    protected Place<T> AddPlace<T>(string name, T initial) where T : notnull
        => AddPlace<T>(name, Multiset.Of(initial));
    protected Place<T> AddPlace<T>(string name) where T : notnull
        => AddPlace<T>(name, null);

    protected Place<T> AddPlace<T>(Multiset<T>? initial = null) where T : notnull
        => AddPlace<T>(Pluralize<T>(), initial);

    private static string Pluralize<T>()
        => typeof(T).Name + 's'; // TODO: Make more sophisticated...

    /// <summary>
    /// Starts building a new transition. Call <see cref="TransitionBuilder.Build"/> to
    /// finalise it and register it with the model.
    /// </summary>
    protected TransitionBuilder AddTransition(string name) => new(name, this);

    /// <summary>
    /// The global clock the transitions of this model are enabled against. Zero and never
    /// advancing in an untimed model.
    /// </summary>
    internal virtual CpnTime Clock => CpnTime.Zero;

    internal void RegisterTransition(Transition t)
    {
        if (_transitions.Any(x => x.Name == t.Name))
            throw new InvalidOperationException(
                $"Model '{Name}' already has a transition named '{t.Name}'. Transition names identify " +
                "binding elements and must be unique within a model.");
        ValidateUniqueVariableNames(t);
        _transitions.Add(t);
    }

    /// <summary>
    /// Verifies that no two <em>distinct</em> <see cref="Var{T}"/> instances of one transition
    /// share the same <see cref="Var{T}.Name"/>, because a binding of the transition identifies
    /// its variables by name (<see cref="BindingSnapshot"/>). Distinct variables of the same name
    /// in different transitions are fine: variables are named after their C# symbols, and two
    /// transitions or pages each declaring a local <c>p</c> is ordinary C#.
    /// </summary>
    /// <exception cref="InvalidOperationException">A duplicate variable name is found.</exception>
    private void ValidateUniqueVariableNames(Transition transition)
    {
        var byName = new Dictionary<string, IVar>(StringComparer.Ordinal);
        foreach (var v in transition.Variables)
        {
            if (byName.TryGetValue(v.Name, out var existing) && !ReferenceEquals(existing, v))
                throw new InvalidOperationException(
                    $"Duplicate variable name '{v.Name}' in transition '{transition.Name}' of model '{Name}': " +
                    "two distinct Var instances share the same Name. Give each variable a unique name, " +
                    "or reuse the same Var instance across arcs.");
            byName[v.Name] = v;
        }
    }

    /// <summary>
    /// Adds a place to this model's place list so it participates in Reset / GetState /
    /// SetState; also how <see cref="HierarchicalCpnModel"/> takes over the places of a sub-page.
    /// </summary>
    internal void InjectPlace(IPlace place)
    {
        if (_places.Any(p => p.Name == place.Name))
            throw new InvalidOperationException(
                $"Model '{Name}' already has a place named '{place.Name}'. Place names identify the " +
                "places of a marking and must be unique within a model (give the places of each " +
                "instance of a sub-page distinct names).");
        _places.Add(place);
    }

    // ── Public structure ──────────────────────────────────────────────────────

    public IReadOnlyList<IPlace> Places => _places.AsReadOnly();
    public IReadOnlyList<Transition> Transitions => _transitions.AsReadOnly();

    // ── Steps (Jensen & Kristensen 2009, Definitions 4.3 (6), 4.4 and 4.5) ────

    /// <summary>
    /// Is the step <paramref name="step"/> — a non-empty multiset of binding elements, given as a
    /// list in which a binding element may appear several times — enabled in the current marking?
    /// Definition 4.4: <c>∀(t,b) ∈ Y: G(t)⟨b⟩</c> and <c>∀p ∈ P: Σ_{(t,b)∈Y} E(p,t)⟨b⟩ ≤ M(p)</c>.
    /// Two binding elements are <em>concurrently enabled</em> when the step containing both is
    /// enabled; a binding element is concurrently enabled with itself when the step containing
    /// it twice is enabled.
    /// </summary>
    public bool IsEnabled(IReadOnlyList<BindingSnapshot> step)
        => StepRule.TryCompute(Owned(step), produce: false) is not null;

    /// <inheritdoc cref="IsEnabled(IReadOnlyList{BindingSnapshot})"/>
    public bool IsEnabled(params BindingSnapshot[] step) => IsEnabled((IReadOnlyList<BindingSnapshot>)step);

    /// <summary>
    /// Lets the step occur. Definition 4.5: for every place
    /// <c>M₂(p) = (M₁(p) − Σ_{(t,b)∈Y} E(p,t)⟨b⟩) + Σ_{(t,b)∈Y} E(t,p)⟨b⟩</c>.
    /// The effect equals that of the binding elements occurring one after another in any order,
    /// but the step is checked and applied as a whole (all-or-nothing).
    /// </summary>
    /// <exception cref="InvalidOperationException">The step is not enabled in the current marking.</exception>
    public void Occur(IReadOnlyList<BindingSnapshot> step)
        => StepRule.Apply(StepRule.TryCompute(Owned(step), produce: true)
            ?? throw new InvalidOperationException("The step is not enabled in the current marking."));

    /// <inheritdoc cref="Occur(IReadOnlyList{BindingSnapshot})"/>
    public void Occur(params BindingSnapshot[] step) => Occur((IReadOnlyList<BindingSnapshot>)step);

    /// <summary>Checks that <paramref name="step"/> is a non-empty multiset of binding elements of this model.</summary>
    private IReadOnlyList<BindingSnapshot> Owned(IReadOnlyList<BindingSnapshot> step)
    {
        if (step.Count == 0)
            throw new ArgumentException("A step is a non-empty multiset of binding elements.", nameof(step));
        foreach (var be in step)
            if (!_transitions.Contains(be.Transition))
                throw new ArgumentException(
                    $"Binding element of transition '{be.Transition.Name}' does not belong to model '{Name}'.", nameof(step));
        return step;
    }

    // ── State management ──────────────────────────────────────────────────────

    /// <summary>Resets the model to its initial state <c>M₀</c> (Definition 4.3 (2)).</summary>
    public virtual void Reset()
    {
        foreach (var p in _places) p.Reset();
    }

    /// <summary>Returns an immutable snapshot of the current state.</summary>
    public virtual CpnState GetState()
    {
        var markings = new Dictionary<IPlace, object>(ReferenceEqualityComparer.Instance);
        foreach (var p in _places)
            markings[p] = ((IPlaceInternal)p).GetMarkingObject();
        return new CpnState(markings);
    }

    /// <summary>Restores a previously captured state.</summary>
    public virtual void SetState(CpnState state)
    {
        foreach (var p in _places)
            if (state.Markings.TryGetValue(p, out var m))
                ((IPlaceInternal)p).SetMarkingObject(m);
    }

    /// <summary>
    /// Attempts to migrate the marking from <paramref name="source"/> into this model.
    /// For each place in this model a matching place in <paramref name="source"/> is looked
    /// up by name.  If found and the token types are identical the marking is copied.
    /// Between two timed models the global clock is carried over as well, so migrated tokens
    /// keep their meaning relative to the clock.
    /// </summary>
    /// <returns>
    /// A tuple of (restored, skipped) counts, where <c>restored</c> is the number of
    /// places whose marking was successfully transferred and <c>skipped</c> is the number
    /// that were left at their initial marking (new place, type changed, or copy failed).
    /// </returns>
    public (int Restored, int Skipped) MigrateMarkingFrom(CpnModel source)
    {
        var snap = source.Places.ToDictionary(
            p => p.Name,
            p => (p.TypeName, Marking: ((IPlaceInternal)p).GetMarkingObject()));

        int restored = 0, skipped = 0;
        foreach (var place in _places)
        {
            if (!snap.TryGetValue(place.Name, out var s))     { skipped++; continue; }
            if (s.TypeName != place.TypeName)                  { skipped++; continue; }
            try { ((IPlaceInternal)place).SetMarkingObject(s.Marking); restored++; }
            catch { skipped++; }
        }
        if (this is TimedCpnModel timed && source is TimedCpnModel timedSource)
            timed.SetClock(timedSource.GlobalClock);
        return (restored, skipped);
    }
}
