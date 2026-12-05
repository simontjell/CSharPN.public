namespace CSharPN.Analysis;

/// <summary>
/// A formula of Computation Tree Logic over the markings of a state space, in the spirit
/// of CPN Tools' ASK-CTL. Atomic propositions are ordinary C# predicates on
/// <see cref="StateNode"/>, so they can use the typed markings of the model's places.
/// </summary>
/// <remarks>
/// Paths are <em>maximal</em> occurrence sequences: infinite, or finite and ending in a dead
/// marking. Hence <c>AF p</c> fails if the system can stop before <c>p</c> holds, <c>EG p</c>
/// holds in a dead marking satisfying <c>p</c>, and <c>AX p</c> holds vacuously in a dead
/// marking. Formulas are checked with the classical labelling algorithm (Clarke, Emerson &amp;
/// Sistla 1986) in time linear in the size of the state space and of the formula.
/// </remarks>
public abstract class Ctl
{
    private protected Ctl() { }

    // ── Constructors ──────────────────────────────────────────────────────────

    /// <summary>An atomic proposition.</summary>
    public static Ctl Atom(string name, Func<StateNode, bool> predicate) => new AtomF(name, predicate);

    public static Ctl True  { get; } = new AtomF("true",  _ => true);
    public static Ctl False { get; } = new AtomF("false", _ => false);

    /// <summary>Holds in dead markings.</summary>
    public static Ctl Dead { get; } = new AtomF("dead", n => n.IsDead);

    /// <summary>Holds where a binding element of the transition can occur next.</summary>
    public static Ctl Enabled(string transitionName) => new AtomF($"enabled({transitionName})", n => n.CanOccur(transitionName));

    public static Ctl Not(Ctl f)             => new NotF(f);
    public static Ctl And(Ctl a, Ctl b)      => new AndF(a, b);
    public static Ctl Or(Ctl a, Ctl b)       => new OrF(a, b);
    public static Ctl Implies(Ctl a, Ctl b)  => new ImpliesF(a, b);

    /// <summary>Some successor satisfies f.</summary>
    public static Ctl EX(Ctl f) => new EXF(f);
    /// <summary>Every successor satisfies f (vacuously true in dead markings).</summary>
    public static Ctl AX(Ctl f) => new AXF(f);
    /// <summary>On some path, f eventually holds.</summary>
    public static Ctl EF(Ctl f) => new EUF(True, f, "EF");
    /// <summary>On every path, f eventually holds.</summary>
    public static Ctl AF(Ctl f) => new AUF(True, f, "AF");
    /// <summary>On some path, f always holds.</summary>
    public static Ctl EG(Ctl f) => new EGF(f);
    /// <summary>On every path, f always holds.</summary>
    public static Ctl AG(Ctl f) => new AGF(f);
    /// <summary>On some path, a holds until b holds.</summary>
    public static Ctl EU(Ctl a, Ctl b) => new EUF(a, b, null);
    /// <summary>On every path, a holds until b holds.</summary>
    public static Ctl AU(Ctl a, Ctl b) => new AUF(a, b, null);

    public static Ctl operator !(Ctl f)        => Not(f);
    public static Ctl operator &(Ctl a, Ctl b) => And(a, b);
    public static Ctl operator |(Ctl a, Ctl b) => Or(a, b);

    // ── Nodes of the formula tree ─────────────────────────────────────────────

    internal sealed class AtomF(string name, Func<StateNode, bool> p) : Ctl
    {
        public readonly Func<StateNode, bool> P = p;
        public override string ToString() => name;
    }
    internal sealed class NotF(Ctl f) : Ctl
    {
        public readonly Ctl F = f;
        public override string ToString() => $"¬{Paren(F)}";
    }
    internal sealed class AndF(Ctl a, Ctl b) : Ctl
    {
        public readonly Ctl A = a, B = b;
        public override string ToString() => $"{Paren(A)} ∧ {Paren(B)}";
    }
    internal sealed class OrF(Ctl a, Ctl b) : Ctl
    {
        public readonly Ctl A = a, B = b;
        public override string ToString() => $"{Paren(A)} ∨ {Paren(B)}";
    }
    internal sealed class ImpliesF(Ctl a, Ctl b) : Ctl
    {
        public readonly Ctl A = a, B = b;
        public override string ToString() => $"{Paren(A)} ⇒ {Paren(B)}";
    }
    internal sealed class EXF(Ctl f) : Ctl
    {
        public readonly Ctl F = f;
        public override string ToString() => $"EX {Paren(F)}";
    }
    internal sealed class AXF(Ctl f) : Ctl
    {
        public readonly Ctl F = f;
        public override string ToString() => $"AX {Paren(F)}";
    }
    internal sealed class EGF(Ctl f) : Ctl
    {
        public readonly Ctl F = f;
        public override string ToString() => $"EG {Paren(F)}";
    }
    internal sealed class AGF(Ctl f) : Ctl
    {
        public readonly Ctl F = f;
        public override string ToString() => $"AG {Paren(F)}";
    }
    internal sealed class EUF(Ctl a, Ctl b, string? unary) : Ctl
    {
        public readonly Ctl A = a, B = b;
        public override string ToString() => unary is null ? $"E[{A} U {B}]" : $"{unary} {Paren(B)}";
    }
    internal sealed class AUF(Ctl a, Ctl b, string? unary) : Ctl
    {
        public readonly Ctl A = a, B = b;
        public override string ToString() => unary is null ? $"A[{A} U {B}]" : $"{unary} {Paren(B)}";
    }

    private static string Paren(Ctl f) => f is AtomF or NotF or EXF or AXF or EGF or AGF or EUF or AUF ? f.ToString()! : $"({f})";
}

/// <summary>Labelling algorithm with memoisation, plus counterexample and witness extraction.</summary>
internal sealed class CtlEvaluator(StateSpace space)
{
    private readonly Dictionary<Ctl, bool[]> _memo = new(ReferenceEqualityComparer.Instance);
    private readonly int _n = space.Nodes.Count;

    public bool[] Sat(Ctl f)
    {
        if (_memo.TryGetValue(f, out var cached)) return cached;
        var r = f switch
        {
            Ctl.AtomF a    => space.Nodes.Select(a.P).ToArray(),
            Ctl.NotF x     => Sat(x.F).Select(v => !v).ToArray(),
            Ctl.AndF x     => Zip(Sat(x.A), Sat(x.B), (p, q) => p && q),
            Ctl.OrF x      => Zip(Sat(x.A), Sat(x.B), (p, q) => p || q),
            Ctl.ImpliesF x => Zip(Sat(x.A), Sat(x.B), (p, q) => !p || q),
            Ctl.EXF x      => ExistsNext(Sat(x.F)),
            Ctl.AXF x      => ExistsNext(Sat(x.F).Select(v => !v).ToArray()).Select(v => !v).ToArray(),
            Ctl.EUF x      => ExistsUntil(Sat(x.A), Sat(x.B)),
            Ctl.EGF x      => ExistsGlobally(Sat(x.F)),
            Ctl.AGF x      => ExistsUntil(True(), Not(Sat(x.F))).Select(v => !v).ToArray(),
            Ctl.AUF x      => AllUntil(Sat(x.A), Sat(x.B)),
            _ => throw new NotSupportedException(f.GetType().Name),
        };
        _memo[f] = r;
        return r;
    }

    private bool[] True() => Enumerable.Repeat(true, _n).ToArray();
    private static bool[] Not(bool[] a) => a.Select(v => !v).ToArray();
    private static bool[] Zip(bool[] a, bool[] b, Func<bool, bool, bool> op)
    {
        var r = new bool[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = op(a[i], b[i]);
        return r;
    }

    private bool[] ExistsNext(bool[] f)
    {
        var r = new bool[_n];
        foreach (var node in space.Nodes)
            r[node.Id - 1] = node.Out.Any(a => f[a.Target.Id - 1]);
        return r;
    }

    /// <summary>E[a U b]: backward search from b through a.</summary>
    private bool[] ExistsUntil(bool[] a, bool[] b)
    {
        var r = (bool[])b.Clone();
        var queue = new Queue<StateNode>(space.Nodes.Where(n => b[n.Id - 1]));
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            foreach (var arc in n.In)
            {
                var p = arc.Source.Id - 1;
                if (!r[p] && a[p]) { r[p] = true; queue.Enqueue(arc.Source); }
            }
        }
        return r;
    }

    /// <summary>
    /// EG f over maximal paths: the greatest set Z ⊆ f in which every node is dead or has a
    /// successor in Z. Nodes are removed while they have no successor left in Z.
    /// </summary>
    private bool[] ExistsGlobally(bool[] f)
    {
        var z = (bool[])f.Clone();
        var succInZ = new int[_n];
        foreach (var n in space.Nodes)
            succInZ[n.Id - 1] = n.Out.Count(a => z[a.Target.Id - 1]);

        var queue = new Queue<StateNode>(space.Nodes.Where(n => z[n.Id - 1] && !n.IsDead && succInZ[n.Id - 1] == 0));
        foreach (var n in queue) z[n.Id - 1] = false;
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            foreach (var arc in n.In)
            {
                var p = arc.Source.Id - 1;
                if (!z[p]) continue;
                if (--succInZ[p] == 0) { z[p] = false; queue.Enqueue(arc.Source); }
            }
        }
        return z;
    }

    /// <summary>A[a U b] = ¬(E[¬b U (¬a ∧ ¬b)] ∨ EG ¬b).</summary>
    private bool[] AllUntil(bool[] a, bool[] b)
    {
        var nb = Not(b);
        var bad = Zip(ExistsUntil(nb, Zip(Not(a), nb, (p, q) => p && q)), ExistsGlobally(nb), (p, q) => p || q);
        return Not(bad);
    }

    // ── Counterexamples: why does f fail in node s? ───────────────────────────

    public Trace? Counterexample(Ctl f, StateNode s)
    {
        var steps = Explain(f, s, out var loop);
        return steps is null ? null : new Trace(s, steps, loop);
    }

    /// <summary>Steps from <paramref name="s"/> demonstrating that f fails there (null when no finite explanation is produced).</summary>
    private List<StateArc>? Explain(Ctl f, StateNode s, out int? loop)
    {
        loop = null;
        switch (f)
        {
            case Ctl.AGF x:
            {
                // A path to a node violating the body, then why the body fails there.
                var ok = Sat(x.F);
                var path = space.FindSteps(s, n => !ok[n.Id - 1]);
                if (path is null) return null;
                var end = path.Count == 0 ? s : path[^1].Target;
                var rest = Explain(x.F, end, out var l);
                if (rest is null) return path;
                if (l is not null) loop = l + path.Count;
                return [.. path, .. rest];
            }
            case Ctl.AUF x:
            {
                // Either a path along ¬b to a node with ¬a ∧ ¬b, or a ¬b behaviour that never ends.
                var a = Sat(x.A); var b = Sat(x.B);
                var eg = ExistsGlobally(Not(b));
                if (eg[s.Id - 1])
                {
                    var (steps, l) = space.Lasso(s, eg);
                    loop = l;
                    return steps;
                }
                return space.FindSteps(s, n => !a[n.Id - 1] && !b[n.Id - 1], n => !b[n.Id - 1]);
            }
            case Ctl.ImpliesF x:
                return Explain(x.B, s, out loop);
            case Ctl.AndF x:
                return Sat(x.A)[s.Id - 1] ? Explain(x.B, s, out loop) : Explain(x.A, s, out loop);
            case Ctl.AXF x:
            {
                var ok = Sat(x.F);
                var arc = s.Out.FirstOrDefault(a => !ok[a.Target.Id - 1]);
                if (arc is null) return null;
                var rest = Explain(x.F, arc.Target, out var l);
                if (l is not null) loop = l + 1;
                return rest is null ? [arc] : [arc, .. rest];
            }
            case Ctl.NotF { F: Ctl.EUF eu }:
                // ¬E[a U b] fails ⇔ E[a U b] holds: show the witness.
                return Witness(eu, s)?.Steps.ToList();
            case Ctl.NotF { F: Ctl.EGF eg }:
                return Witness(eg, s) is { } w ? LoopOf(w, out loop) : null;
            default:
                return null;
        }
    }

    private static List<StateArc> LoopOf(Trace w, out int? loop)
    {
        loop = w.LoopStart;
        return w.Steps.ToList();
    }

    // ── Witnesses: why does f hold in node s? ────────────────────────────────

    public Trace? Witness(Ctl f, StateNode s)
    {
        switch (f)
        {
            case Ctl.EUF x:
            {
                var a = Sat(x.A); var b = Sat(x.B);
                var steps = space.FindSteps(s, n => b[n.Id - 1], n => a[n.Id - 1]);
                return steps is null ? null : new Trace(s, steps);
            }
            case Ctl.EGF x:
            {
                var z = ExistsGlobally(Sat(x.F));
                if (!z[s.Id - 1]) return null;
                var (steps, loop) = space.Lasso(s, z);
                return new Trace(s, steps, loop);
            }
            case Ctl.EXF x:
            {
                var ok = Sat(x.F);
                var arc = s.Out.FirstOrDefault(a => ok[a.Target.Id - 1]);
                return arc is null ? null : new Trace(s, [arc]);
            }
            case Ctl.NotF { F: Ctl.AGF ag }:
                return Counterexample(ag, s);
            case Ctl.NotF { F: Ctl.AUF au }:
                return Counterexample(au, s);
            case Ctl.OrF x:
                return Sat(x.A)[s.Id - 1] ? Witness(x.A, s) : Witness(x.B, s);
            default:
                return null;
        }
    }
}
