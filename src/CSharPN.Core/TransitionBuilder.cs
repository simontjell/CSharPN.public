using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace CSharPN.Core;

/// <summary>
/// Fluent builder for <see cref="Transition"/>. Obtain via <see cref="CpnModel.AddTransition"/>.
/// </summary>
/// <remarks>
/// <para>
/// The order of <c>Input</c>/<c>Output</c>/<c>Guard</c> calls is irrelevant for the semantics,
/// exactly as arc placement is irrelevant in CPN Tools. Any variable may be bound by any input
/// arc that carries it; expression arcs and the guard are evaluated once all variables are bound.
/// </para>
/// <para>
/// Inscriptions are taken as expression trees (<c>() =&gt; x.Val + 1</c>), so the builder can
/// read them without evaluating them: it finds the variables they use — <c>Var(t)</c>,
/// Definition 4.3 (3) — and derives the text shown on the net. A variable that no input arc
/// binds is a <em>free variable</em> and is bound by enumerating its colour set.
/// </para>
/// <para>
/// An inscription that cannot be written as an expression tree (it needs statements, a tuple
/// literal, …) has an overload taking a plain delegate and an explicit label. The builder
/// cannot look inside a delegate, so variables that occur only there must be declared with
/// <see cref="Free{T}"/>.
/// </para>
/// <para>
/// A timed place (<c>Place&lt;Timed&lt;T&gt;&gt;</c>) has colour set <c>T</c>: its arcs are
/// <c>TimedInput</c>/<c>TimedOutput</c>, whose inscriptions denote colours. Time stamps are not
/// visible to inscriptions — a token is removed when it is ready and produced with time stamp
/// <c>clock + delays</c> (Jensen &amp; Kristensen 2009, Chapter 10).
/// </para>
/// </remarks>
public sealed class TransitionBuilder
{
    private readonly string   _name;
    private readonly CpnModel _model;
    private readonly List<IInputArc>  _inputArcs  = [];
    private readonly List<IOutputArc> _outputArcs = [];
    private readonly List<IVar>       _referencedVars = [];   // Var(t) contributions from inscriptions other than pattern arcs
    private Func<bool>? _guard;
    private string?     _guardLabel;
    private string?     _guardProblem;
    private Func<int>?  _delay;

    internal TransitionBuilder(string name, CpnModel model)
    {
        _name  = name;
        _model = model;
    }

    // ── Input arcs ────────────────────────────────────────────────────────────

    /// <summary>
    /// Adds an input arc with inscription <c>count`var</c>: binds <paramref name="var"/> to one
    /// token colour of <paramref name="place"/> and demands <paramref name="count"/> copies of it.
    /// If the same variable occurs on several input arcs it is bound to the same value on all
    /// of them (unification).
    /// </summary>
    public TransitionBuilder Input<T>(Place<T> place, Var<T> var, int count = 1,
        [CallerArgumentExpression(nameof(var))] string? symbol = null) where T : notnull
    {
        RequireUntimed(place, nameof(TimedInput));
        var.NameFromSymbol(symbol);
        _inputArcs.Add(new PatternInputArc<T, T>(place, var, count, UntimedAccess<T>.Instance));
        return this;
    }

    /// <summary>
    /// Adds an input arc whose inscription is the multiset expression <paramref name="expr"/>.
    /// The expression may use any variable of the transition, no matter which arc binds it; it
    /// is evaluated only under complete bindings and cannot bind variables itself. The
    /// inscription shown is derived from the expression.
    /// </summary>
    public TransitionBuilder Input<T>(Place<T> place, Expression<Func<Multiset<T>>> expr) where T : notnull
        => Input(place, Inspect(expr, out var label), label);

    /// <summary>Adds an input arc whose inscription is the single-token expression <paramref name="expr"/>.</summary>
    public TransitionBuilder Input<T>(Place<T> place, Expression<Func<T>> expr) where T : notnull
        => Input(place, Inspect(expr, out var label), label);

    /// <summary>
    /// Adds a multiset input arc given as a plain delegate with an explicit inscription.
    /// Variables that occur only in such an expression must be declared with <see cref="Free{T}"/>.
    /// </summary>
    public TransitionBuilder Input<T>(Place<T> place, Func<Multiset<T>> expr, string label) where T : notnull
    {
        RequireUntimed(place, nameof(TimedInput));
        _inputArcs.Add(new ExprInputArc<T, T>(place, expr, label, UntimedAccess<T>.Instance));
        return this;
    }

    /// <summary>Adds a single-token input arc given as a plain delegate with an explicit inscription.</summary>
    public TransitionBuilder Input<T>(Place<T> place, Func<T> expr, string label) where T : notnull
        => Input(place, Single(expr), label);

    // ── Input arcs on timed places ────────────────────────────────────────────

    /// <summary>
    /// Adds an input arc <c>count`var</c> on a timed place: binds <paramref name="var"/> to the
    /// <em>colour</em> of <paramref name="count"/> ready tokens (time stamp ≤ global clock).
    /// Binding elements differ by colour, never by time stamp.
    /// </summary>
    public TransitionBuilder TimedInput<T>(Place<Timed<T>> place, Var<T> var, int count = 1,
        [CallerArgumentExpression(nameof(var))] string? symbol = null)
        where T : notnull
    {
        var.NameFromSymbol(symbol);
        _inputArcs.Add(new PatternInputArc<Timed<T>, T>(place, var, count, TimedAccess<T>.Instance));
        return this;
    }

    /// <summary>
    /// Adds an input arc on a timed place whose inscription is a multiset expression over
    /// colours; it demands that many <em>ready</em> tokens of each colour.
    /// </summary>
    public TransitionBuilder TimedInput<T>(Place<Timed<T>> place, Expression<Func<Multiset<T>>> expr) where T : notnull
        => TimedInput(place, Inspect(expr, out var label), label);

    /// <summary>Adds an input arc on a timed place demanding one ready token of the colour <paramref name="expr"/>.</summary>
    public TransitionBuilder TimedInput<T>(Place<Timed<T>> place, Expression<Func<T>> expr) where T : notnull
        => TimedInput(place, Single(Inspect(expr, out var label)), label);

    /// <summary>
    /// Adds a multiset input arc on a timed place given as a plain delegate with an explicit
    /// inscription. Variables that occur only there must be declared with <see cref="Free{T}"/>.
    /// </summary>
    public TransitionBuilder TimedInput<T>(Place<Timed<T>> place, Func<Multiset<T>> expr, string label) where T : notnull
    {
        _inputArcs.Add(new ExprInputArc<Timed<T>, T>(place, expr, label, TimedAccess<T>.Instance));
        return this;
    }

    // ── Output arcs ───────────────────────────────────────────────────────────

    /// <summary>
    /// Adds an output arc that produces a single token with the value of <paramref name="var"/>.
    /// The arc inscription defaults to the variable name.
    /// </summary>
    public TransitionBuilder Output<T>(Place<T> place, Var<T> var, string? label = null,
        [CallerArgumentExpression(nameof(var))] string? symbol = null) where T : notnull
    {
        var.NameFromSymbol(symbol);
        _referencedVars.Add(var);
        return Output(place, Single(() => var.Val), label ?? var.Name);
    }

    /// <summary>
    /// Adds an output arc producing the single token <paramref name="expr"/>. The inscription
    /// is derived from the expression: <c>() =&gt; x.Val * 2</c> shows <c>x * 2</c>.
    /// </summary>
    public TransitionBuilder Output<T>(Place<T> place, Expression<Func<T>> expr) where T : notnull
        => Output(place, Single(Inspect(expr, out var label)), label);

    /// <summary>Adds an output arc producing the multiset <paramref name="expr"/>, with the inscription derived from it.</summary>
    public TransitionBuilder Output<T>(Place<T> place, Expression<Func<Multiset<T>>> expr) where T : notnull
        => Output(place, Inspect(expr, out var label), label);

    /// <summary>
    /// Adds a single-token output arc given as a plain delegate with an explicit inscription.
    /// Variables that occur only in such an expression must be declared with <see cref="Free{T}"/>.
    /// </summary>
    public TransitionBuilder Output<T>(Place<T> place, Func<T> expr, string label) where T : notnull
        => Output(place, Single(expr), label);

    /// <summary>Adds a multiset output arc given as a plain delegate with an explicit inscription.</summary>
    public TransitionBuilder Output<T>(Place<T> place, Func<Multiset<T>> expr, string label) where T : notnull
    {
        RequireUntimed(place, nameof(TimedOutput));
        _outputArcs.Add(new OutputArc<T>(place, expr, label));
        return this;
    }

    // ── Output arcs on timed places ───────────────────────────────────────────

    /// <summary>
    /// Adds an output arc <c>expr @+ delay</c> to a timed place. The produced token gets the
    /// time stamp <c>clock + transition delay + delay</c>.
    /// </summary>
    public TransitionBuilder TimedOutput<T>(Place<Timed<T>> place, Expression<Func<T>> expr, int delay = 0)
        where T : notnull
        => TimedOutput(place, Single(Inspect(expr, out var label)), () => delay, TimedLabel(label, delay));

    /// <summary>Adds an output arc <c>expr @+ delay</c> whose delay is an expression evaluated per occurrence.</summary>
    public TransitionBuilder TimedOutput<T>(Place<Timed<T>> place, Expression<Func<T>> expr, Expression<Func<int>> delay)
        where T : notnull
    {
        var value = Single(Inspect(expr, out var label));
        return TimedOutput(place, value, Inspect(delay, out var delayLabel), TimedLabel(label, delayLabel));
    }

    /// <summary>Adds an output arc producing a multiset of tokens, all with time stamp <c>clock + transition delay + delay</c>.</summary>
    public TransitionBuilder TimedOutput<T>(Place<Timed<T>> place, Expression<Func<Multiset<T>>> expr, int delay = 0)
        where T : notnull
        => TimedOutput(place, Inspect(expr, out var label), () => delay, TimedLabel(label, delay));

    /// <summary>Adds a multiset output arc <c>expr @+ delay</c> whose delay is an expression evaluated per occurrence.</summary>
    public TransitionBuilder TimedOutput<T>(Place<Timed<T>> place, Expression<Func<Multiset<T>>> expr, Expression<Func<int>> delay)
        where T : notnull
    {
        var value = Inspect(expr, out var label);
        return TimedOutput(place, value, Inspect(delay, out var delayLabel), TimedLabel(label, delayLabel));
    }

    /// <summary>
    /// Adds an output arc to a timed place given as plain delegates with an explicit inscription.
    /// Variables that occur only there must be declared with <see cref="Free{T}"/>.
    /// </summary>
    public TransitionBuilder TimedOutput<T>(Place<Timed<T>> place, Func<Multiset<T>> expr, Func<int> delay, string label)
        where T : notnull
    {
        _outputArcs.Add(new TimedOutputArc<T>(place, expr, delay, label));
        return this;
    }

    /// <summary>
    /// Sets the time delay inscription of the transition (<c>@+delay</c>). It is added to the
    /// time stamp of every token the transition produces on a timed place.
    /// </summary>
    public TransitionBuilder Delay(int delay)
    {
        _delay = () => delay;
        return this;
    }

    /// <summary>
    /// Sets the time delay inscription of the transition as an expression. It is evaluated
    /// once per occurrence, so all timed output arcs of that occurrence see the same delay.
    /// </summary>
    public TransitionBuilder Delay(Expression<Func<int>> delay)
    {
        _delay = Inspect(delay, out _);
        return this;
    }

    // ── Free variables ────────────────────────────────────────────────────────

    /// <summary>
    /// Declares that <paramref name="var"/> belongs to <c>Var(t)</c> although the builder cannot
    /// see it: it is used only in an inscription given as a plain delegate. If no input arc
    /// binds it, the variable is bound by enumerating its <see cref="Var{T}.Domain"/>, giving
    /// one binding element per value, just like CPN Tools binds a variable of a small colour
    /// set. Not needed for inscriptions given as expression trees; harmless for a variable
    /// that is bound by an input arc.
    /// </summary>
    public TransitionBuilder Free<T>(Var<T> var,
        [CallerArgumentExpression(nameof(var))] string? symbol = null) where T : notnull
    {
        var.NameFromSymbol(symbol);
        _referencedVars.Add(var);
        return this;
    }

    // ── Guard ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Sets the guard. The guard is an expression over the values of the transition's
    /// variables and over constants of the net; it may not read a place, the model or any
    /// other reference that could carry state (<see cref="GuardRule"/>) — checked by
    /// <see cref="Build"/>. Variables it reads are added to <c>Var(t)</c>. The display label
    /// is derived from the expression body — <c>() =&gt; p.Val == a.Val.Owner</c> shows
    /// <c>[p == a.Owner]</c> — unless <paramref name="label"/> is given.
    /// </summary>
    /// <remarks>
    /// The guard is taken as an expression tree rather than a delegate so that it can be
    /// inspected; a condition that needs statements belongs in a static method called from
    /// the expression. <see cref="GuardScope.Strict"/> catches marking reads made inside
    /// such a method at runtime. A transition has one guard; write a conjunction with
    /// <c>&amp;&amp;</c>.
    /// </remarks>
    public TransitionBuilder Guard(Expression<Func<bool>> guard, string? label = null)
    {
        if (_guard is not null)
            throw new InvalidOperationException(
                $"Transition '{_name}' already has a guard. A transition has one guard; combine the conditions with &&.");

        VarCollector.Collect(guard);   // names the variables after their C# symbols
        var (problem, variables) = GuardRule.Inspect(guard);
        _guardProblem = problem;
        _guard        = guard.Compile();
        _guardLabel   = label ?? $"[{InscriptionFormatter.Format(guard.Body)}]";
        _referencedVars.AddRange(variables);
        return this;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads an inscription without evaluating it: records the variables it uses as part of
    /// <c>Var(t)</c> (naming them after their C# symbols), derives its label, and compiles it.
    /// </summary>
    private Func<TResult> Inspect<TResult>(Expression<Func<TResult>> inscription, out string label)
    {
        _referencedVars.AddRange(VarCollector.Collect(inscription));   // before the label: it shows their names
        label = InscriptionFormatter.Format(inscription.Body);
        return inscription.Compile();
    }

    /// <summary>A single-token expression <c>e</c> as the multiset expression <c>1`e</c>.</summary>
    private static Func<Multiset<T>> Single<T>(Func<T> expr) where T : notnull
        => () => Multiset<T>.Empty.Add(expr());

    private static string TimedLabel(string label, int delay) => delay == 0 ? label : $"{label}@+{delay}";

    private static string TimedLabel(string label, string delay)
        => delay.Any(char.IsWhiteSpace) ? $"{label}@+({delay})" : $"{label}@+{delay}";

    /// <summary>
    /// An arc expression on a timed place denotes colours; the generic arcs would instead see
    /// time-stamped tokens, which lets a binding depend on a time stamp and makes enabling
    /// depend on the order of arcs. They are therefore not allowed on timed places.
    /// </summary>
    private void RequireUntimed<T>(Place<T> place, string timedMethod) where T : notnull
    {
        if (typeof(ITimedToken).IsAssignableFrom(typeof(T)))
            throw new InvalidOperationException(
                $"Transition '{_name}': \"{place.Name}\" is a timed place; use {timedMethod}(...) for its arcs. " +
                "An arc inscription on a timed place denotes colours, not time-stamped tokens: tokens are " +
                "removed when they are ready and produced with time stamp clock + delay.");
    }

    // ── Build ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Finalises the transition, computes <c>Var(t)</c>, validates that every variable can be
    /// bound (CPN Tools' syntax check), registers the transition with the model, and returns it.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The guard reads state other than the transition's variables (<see cref="GuardRule"/>), or
    /// a variable is bound by no input arc and its colour set cannot be enumerated
    /// (CPN Tools: "variable cannot be bound").
    /// </exception>
    public Transition Build()
    {
        if (_guardProblem is not null)
            throw new InvalidOperationException(
                $"Transition '{_name}': the guard is not an expression over the transition's variables; " +
                $"{_guardProblem}. {GuardRule.Requirement}");

        // Var(t): variables bound by pattern input arcs first (in arc order), then the remaining
        // variables used by other inscriptions or declared with Free().
        var variables = new List<IVar>();
        var boundByInputArcs = new HashSet<IVar>(ReferenceEqualityComparer.Instance);
        foreach (var arc in _inputArcs)
            if (arc.Variable is { } v && boundByInputArcs.Add(v)) variables.Add(v);

        var free = new List<IVar>();
        foreach (var v in _referencedVars)
        {
            if (boundByInputArcs.Contains(v) || free.Any(f => ReferenceEquals(f, v))) continue;
            if (v.DomainObjects is null)
                throw new InvalidOperationException(
                    $"Transition '{_name}': the variable '{v.Name}' is not bound by any input arc (it occurs only " +
                    "in arc expressions, the guard or the time delay), and its colour set is not enumerable, so " +
                    "it cannot be bound (CPN Tools: \"variable cannot be bound\" — free variables must have a " +
                    "small colour set). Bind it with .Input(place, var), or give the Var a Domain (new Var<T>(domain)).");
            free.Add(v);
            variables.Add(v);
        }

        foreach (var v in variables.Where(v => v.Name.Length == 0))
            throw new InvalidOperationException(
                $"Transition '{_name}': a variable of colour set {v.GetType().GetGenericArguments()[0].Name} has no name. " +
                "A Var is named after the C# variable or field passed to an arc or captured by an inscription; " +
                "this one was only reached through an expression that does not name it (such as vars[i]). " +
                "Give it a name: new Var<T>(\"name\").");

        var model = _model;
        var t = new Transition(_name, _inputArcs, _outputArcs, _guard, _guardLabel, variables, free,
                               _delay, () => model.Clock);
        _model.RegisterTransition(t);
        return t;
    }
}
