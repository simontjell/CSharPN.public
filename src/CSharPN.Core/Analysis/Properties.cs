using System.Text;
using CSharPN.Core;

namespace CSharPN.Analysis;

/// <summary>Outcome of checking a property on a state space.</summary>
public enum Verdict
{
    /// <summary>The property holds.</summary>
    Holds,

    /// <summary>The property is violated; <see cref="PropertyResult.Trace"/> usually shows how.</summary>
    Violated,

    /// <summary>
    /// The state space is partial and the explored part neither proves nor refutes the property
    /// (e.g. no violation of an invariant was found, but unexplored markings could violate it).
    /// </summary>
    Inconclusive,
}

/// <summary>
/// The result of checking a property: the verdict, an explanation, and — for a violated
/// safety or liveness property — a counterexample, or for a satisfied reachability
/// property a witness.
/// </summary>
public sealed class PropertyResult
{
    internal PropertyResult(string property, Verdict verdict, string explanation, Trace? trace = null)
    {
        Property    = property;
        Verdict     = verdict;
        Explanation = explanation;
        Trace       = trace;
    }

    /// <summary>A description of the property that was checked.</summary>
    public string Property { get; }

    public Verdict Verdict { get; }

    /// <summary>True when <see cref="Verdict"/> is <see cref="Verdict.Holds"/>.</summary>
    public bool Holds => Verdict == Verdict.Holds;

    /// <summary>One-sentence explanation of the verdict.</summary>
    public string Explanation { get; }

    /// <summary>Counterexample (when violated) or witness (when a reachability property holds).</summary>
    public Trace? Trace { get; }

    /// <summary>Counterexample, if the property is violated.</summary>
    public Trace? Counterexample => Verdict == Verdict.Violated ? Trace : null;

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append($"{Verdict switch { Verdict.Holds => "Holds", Verdict.Violated => "Violated", _ => "Inconclusive" }}: {Property}");
        sb.AppendLine();
        sb.Append(Explanation);
        if (Trace is not null)
        {
            sb.AppendLine();
            sb.AppendLine(Verdict == Verdict.Violated
                ? $"Counterexample ({Trace.Steps.Count} step{(Trace.Steps.Count == 1 ? "" : "s")}{(Trace.LoopStart is null ? "" : ", then a cycle")}):"
                : $"Witness ({Trace.Steps.Count} step{(Trace.Steps.Count == 1 ? "" : "s")}):");
            sb.Append(Trace);
        }
        return sb.ToString();
    }
}

public sealed partial class StateSpace
{
    private string Partial => $"The state space is partial ({Status}); unexplored markings could decide the property.";

    private string Size => $"{_nodes.Count} reachable marking{(_nodes.Count == 1 ? "" : "s")}";

    // ── Safety ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Invariant: <paramref name="predicate"/> holds in every reachable marking (CTL: AG p).
    /// A violation is reported with a shortest occurrence sequence to a violating marking,
    /// and is conclusive even for a partial state space.
    /// </summary>
    public PropertyResult Always(Func<StateNode, bool> predicate, string? name = null)
    {
        var property = name ?? "invariant holds in every reachable marking";
        // Nodes are in BFS order: minimal depth. A node whose answer depends on successors
        // that are not computed yet is left undecided; the state space is then partial.
        var bad = _nodes.FirstOrDefault(n => StateNode.Decide(() => predicate(n)) == false);
        if (bad is not null)
            return new(property, Verdict.Violated, $"Marking {bad} is reachable and violates the invariant.", PathTo(bad));
        return IsComplete
            ? new(property, Verdict.Holds, $"The invariant holds in all {Size}.")
            : new(property, Verdict.Inconclusive, $"No violation among {Size}. {Partial}");
    }

    /// <summary>No reachable marking satisfies <paramref name="predicate"/> (CTL: AG ¬p).</summary>
    public PropertyResult Never(Func<StateNode, bool> predicate, string? name = null)
        => Always(n => !predicate(n), name ?? "no reachable marking has the property");

    /// <summary>
    /// Reachability: some reachable marking satisfies <paramref name="predicate"/> (CTL: EF p).
    /// When it holds, the result carries a shortest witness sequence.
    /// </summary>
    public PropertyResult Reachable(Func<StateNode, bool> predicate, string? name = null)
    {
        var property = name ?? "a marking with the property is reachable";
        var good = _nodes.FirstOrDefault(n => StateNode.Decide(() => predicate(n)) == true);
        if (good is not null)
            return new(property, Verdict.Holds, $"Marking {good} is reachable in {good.Depth} step{(good.Depth == 1 ? "" : "s")}.", PathTo(good));
        return IsComplete
            ? new(property, Verdict.Violated, $"None of the {Size} has the property.")
            : new(property, Verdict.Inconclusive, $"None of the {Size} explored has the property. {Partial}");
    }

    /// <summary>
    /// Step invariant: every occurring binding element satisfies <paramref name="predicate"/>,
    /// which sees the arc's source marking, binding element and target marking. Use it for
    /// properties about <em>changes</em>, e.g. "a counter never decreases".
    /// </summary>
    public PropertyResult AlwaysOnArcs(Func<StateArc, bool> predicate, string? name = null)
    {
        var property = name ?? "every occurring binding element has the property";
        var bad = _arcs
            .Where(a => StateNode.Decide(() => predicate(a)) == false)
            .OrderBy(a => a.Source.Depth).ThenBy(a => a.Id)
            .FirstOrDefault();
        if (bad is not null)
        {
            var steps = PathTo(bad.Source).Steps.Append(bad).ToList();
            return new(property, Verdict.Violated, $"The binding element {bad} can occur in {bad.Source} and violates the property.",
                       new Trace(Initial, steps));
        }
        return IsComplete
            ? new(property, Verdict.Holds, $"All {_arcs.Count} arcs have the property.")
            : new(property, Verdict.Inconclusive, $"No violation among {_arcs.Count} arcs explored. {Partial}");
    }

    /// <summary>No binding element satisfying <paramref name="predicate"/> can ever occur.</summary>
    public PropertyResult NeverOccurs(Func<StateArc, bool> predicate, string? name = null)
        => AlwaysOnArcs(a => !predicate(a), name ?? "no such binding element can occur");

    /// <summary>
    /// Every dead marking is an intended final marking: the model can only stop in markings
    /// satisfying <paramref name="isFinal"/>. With no predicate, the model must have no dead
    /// markings at all.
    /// </summary>
    public PropertyResult NoDeadlocks(Func<StateNode, bool>? isFinal = null, string? name = null)
    {
        var property = name ?? (isFinal is null ? "no dead markings" : "every dead marking is a proper final marking");
        var bad = DeadMarkings.FirstOrDefault(n => isFinal is null || !isFinal(n));
        if (bad is not null)
            return new(property, Verdict.Violated,
                       $"Marking {bad} is dead{(isFinal is null ? "" : " but not a proper final marking")}.", PathTo(bad));
        var dead = DeadMarkings.Count();
        return IsComplete
            ? new(property, Verdict.Holds, dead == 0 ? $"None of the {Size} is dead." : $"All {dead} dead markings are proper final markings.")
            : new(property, Verdict.Inconclusive, $"No improper dead marking among {Size} explored. {Partial}");
    }

    // ── Liveness ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Inevitability: on every maximal occurrence sequence from the initial marking, a marking
    /// satisfying <paramref name="predicate"/> is eventually reached (CTL: AF p). A violation
    /// is reported as a lasso — a sequence that avoids the property and then cycles forever —
    /// or as a sequence ending in a dead marking that avoids it.
    /// </summary>
    public PropertyResult Eventually(Func<StateNode, bool> predicate, string? name = null)
        => Check(Ctl.AF(Ctl.Atom(name ?? "p", predicate)), name ?? "eventually p");

    /// <summary>
    /// Response ("leads to"): whenever <paramref name="trigger"/> holds, <paramref name="response"/>
    /// holds then or later on every continuation (CTL: AG(p ⇒ AF q)). The counterexample leads to
    /// a trigger marking and continues with a behaviour that never responds.
    /// </summary>
    public PropertyResult LeadsTo(Func<StateNode, bool> trigger, Func<StateNode, bool> response, string? name = null)
        => Check(Ctl.AG(Ctl.Implies(Ctl.Atom("p", trigger), Ctl.AF(Ctl.Atom("q", response)))),
                 name ?? "p leads to q");

    /// <summary>
    /// Home property: from every reachable marking, a marking satisfying
    /// <paramref name="predicate"/> can be reached (CTL: AG EF p). With the predicate
    /// "is the initial marking" this says the system can always be reset.
    /// </summary>
    public PropertyResult AlwaysReachable(Func<StateNode, bool> predicate, string? name = null)
        => Check(Ctl.AG(Ctl.EF(Ctl.Atom("p", predicate))), name ?? "p is always reachable (home predicate)");

    /// <summary>True when <paramref name="transition"/> is live: from every reachable marking some sequence lets it occur.</summary>
    public bool IsLive(Transition transition)
    {
        RequireComplete("Liveness");
        // Live ⇔ every terminal SCC contains an occurrence of the transition.
        return Scc.Terminal.All(c => c.InternalArcs(Scc).Any(a => a.Transition == transition));
    }

    /// <summary>
    /// Liveness of a transition, with a counterexample: a sequence to a marking from which
    /// the transition can never occur again.
    /// </summary>
    public PropertyResult Live(string transitionName)
    {
        var t = TransitionNamed(transitionName);
        var property = $"transition {transitionName} is live";
        if (!IsComplete) return new(property, Verdict.Inconclusive, Partial);
        var bad = Scc.Terminal.FirstOrDefault(c => !c.InternalArcs(Scc).Any(a => a.Transition == t));
        if (bad is null)
            return new(property, Verdict.Holds, $"{transitionName} occurs in every terminal strongly connected component.");
        var target = bad.Nodes.OrderBy(n => n.Depth).First();
        return new(property, Verdict.Violated, $"From marking {target} on, {transitionName} can never occur again.", PathTo(target));
    }

    /// <summary>
    /// The opposite of a dead transition: <paramref name="transitionName"/> can occur at least
    /// once. When it holds, the witness is a shortest sequence ending with an occurrence.
    /// </summary>
    public PropertyResult CanOccur(string transitionName, Func<StateArc, bool>? where = null)
    {
        var t = TransitionNamed(transitionName);
        var property = $"transition {transitionName} can occur";
        var arc = _arcs.Where(a => a.Transition == t && (where is null || where(a)))
                       .OrderBy(a => a.Source.Depth).ThenBy(a => a.Id).FirstOrDefault();
        if (arc is not null)
            return new(property, Verdict.Holds, $"{arc} occurs in {arc.Source}.",
                       new Trace(Initial, PathTo(arc.Source).Steps.Append(arc).ToList()));
        return IsComplete
            ? new(property, Verdict.Violated, $"{transitionName} is dead: it occurs in none of the {Size}.")
            : new(property, Verdict.Inconclusive, $"{transitionName} did not occur in the explored part. {Partial}");
    }

    /// <summary>
    /// Checks a CTL formula in the initial marking (Clarke, Emerson &amp; Sistla 1986), in the
    /// style of CPN Tools' ASK-CTL. Paths are maximal: a path ending in a dead marking is finite.
    /// </summary>
    public PropertyResult Check(Ctl formula, string? name = null)
    {
        var property = name ?? formula.ToString()!;
        if (!IsComplete) return new(property, Verdict.Inconclusive, Partial);

        var eval = new CtlEvaluator(this);
        if (eval.Sat(formula)[0])
        {
            var witness = eval.Witness(formula, Initial);
            return new(property, Verdict.Holds, $"The formula holds in the initial marking ({Size}).",
                       witness is { Steps.Count: > 0 } ? witness : null);
        }
        var cex = eval.Counterexample(formula, Initial);
        return new(property, Verdict.Violated, "The formula does not hold in the initial marking.", cex);
    }

    /// <summary>The set of nodes satisfying <paramref name="formula"/> (complete state spaces only).</summary>
    public IReadOnlyList<StateNode> Satisfying(Ctl formula)
    {
        RequireComplete("CTL model checking");
        var sat = new CtlEvaluator(this).Sat(formula);
        return _nodes.Where(n => sat[n.Id - 1]).ToList();
    }

    private Transition TransitionNamed(string name)
        => Model.Transitions.FirstOrDefault(t => t.Name == name)
           ?? throw new ArgumentException($"Model '{Model.Name}' has no transition named '{name}'.", nameof(name));

    private void RequireComplete(string what)
    {
        if (!IsComplete)
            throw new InvalidOperationException($"{what} requires a complete state space; this one is partial ({Status}).");
    }
}
