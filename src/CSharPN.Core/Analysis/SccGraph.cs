namespace CSharPN.Analysis;

/// <summary>A strongly connected component of the state space.</summary>
public sealed class Scc
{
    internal Scc(int id, List<StateNode> nodes)
    {
        Id    = id;
        Nodes = nodes;
    }

    /// <summary>Component number, starting at 1.</summary>
    public int Id { get; }

    public IReadOnlyList<StateNode> Nodes { get; }

    /// <summary>The components reachable in one step (excluding this one).</summary>
    public IReadOnlyList<Scc> Successors { get; internal set; } = [];

    /// <summary>A terminal component has no arcs to other components.</summary>
    public bool IsTerminal => Successors.Count == 0;

    /// <summary>A trivial component is a single node without a self-loop.</summary>
    public bool IsTrivial => Nodes.Count == 1 && !Nodes[0].Out.Any(a => a.Target == Nodes[0]);

    /// <summary>The arcs whose source and target both lie in this component.</summary>
    public IEnumerable<StateArc> InternalArcs(SccGraph graph)
        => Nodes.SelectMany(n => n.Out).Where(a => graph.ComponentOf(a.Target) == this);

    public override string ToString() => $"SCC {Id} ({Nodes.Count} node{(Nodes.Count == 1 ? "" : "s")})";
}

/// <summary>
/// The SCC graph of a state space (Jensen &amp; Kristensen 2009, Section 9.3): one node per
/// strongly connected component, an arc between two components when an arc of the state
/// space connects them. Home and liveness properties are read off the terminal components.
/// </summary>
public sealed class SccGraph
{
    private readonly Scc[] _componentOf;

    internal SccGraph(StateSpace space)
    {
        var n = space.Nodes.Count;
        _componentOf = new Scc[n];
        var components = Tarjan(space, n);
        Components = components;

        int arcs = 0;
        foreach (var c in components)
        {
            var succ = new HashSet<Scc>();
            foreach (var node in c.Nodes)
                foreach (var a in node.Out)
                {
                    var t = _componentOf[a.Target.Id - 1];
                    if (t == c) continue;
                    succ.Add(t);
                    arcs++;
                }
            c.Successors = succ.OrderBy(s => s.Id).ToList();
        }
        ArcCount = arcs;
        Terminal = components.Where(c => c.IsTerminal).ToList();
    }

    /// <summary>The components, in reverse topological order of discovery renumbered from 1.</summary>
    public IReadOnlyList<Scc> Components { get; }

    /// <summary>
    /// Number of arcs in the SCC graph: the arcs of the state space whose source and target
    /// lie in different components (several arcs may connect the same two components).
    /// </summary>
    public int ArcCount { get; }

    /// <summary>The terminal components: no arc leaves them.</summary>
    public IReadOnlyList<Scc> Terminal { get; }

    /// <summary>The component containing <paramref name="node"/>.</summary>
    public Scc ComponentOf(StateNode node) => _componentOf[node.Id - 1];

    /// <summary>Iterative Tarjan (1972); components numbered in topological order (initial first).</summary>
    private List<Scc> Tarjan(StateSpace space, int n)
    {
        var index   = new int[n];
        var low     = new int[n];
        var onStack = new bool[n];
        Array.Fill(index, -1);
        var stack  = new Stack<int>();
        var found  = new List<List<StateNode>>();
        int counter = 0;

        var call = new Stack<(int v, int next)>();
        for (int root = 0; root < n; root++)
        {
            if (index[root] != -1) continue;
            call.Push((root, 0));
            index[root] = low[root] = counter++;
            stack.Push(root); onStack[root] = true;

            while (call.Count > 0)
            {
                var (v, next) = call.Pop();
                var outArcs = space.Nodes[v].Out;
                if (next < outArcs.Count)
                {
                    call.Push((v, next + 1));
                    var w = outArcs[next].Target.Id - 1;
                    if (index[w] == -1)
                    {
                        index[w] = low[w] = counter++;
                        stack.Push(w); onStack[w] = true;
                        call.Push((w, 0));
                    }
                    else if (onStack[w])
                        low[v] = Math.Min(low[v], index[w]);
                    continue;
                }

                // v is finished
                if (call.Count > 0)
                {
                    var parent = call.Peek().v;
                    low[parent] = Math.Min(low[parent], low[v]);
                }
                if (low[v] == index[v])
                {
                    var comp = new List<StateNode>();
                    int w;
                    do
                    {
                        w = stack.Pop(); onStack[w] = false;
                        comp.Add(space.Nodes[w]);
                    } while (w != v);
                    comp.Sort((a, b) => a.Id.CompareTo(b.Id));
                    found.Add(comp);
                }
            }
        }

        // Tarjan emits components in reverse topological order; number them topologically.
        found.Reverse();
        var result = new List<Scc>(found.Count);
        for (int i = 0; i < found.Count; i++)
        {
            var scc = new Scc(i + 1, found[i]);
            foreach (var node in found[i]) _componentOf[node.Id - 1] = scc;
            result.Add(scc);
        }
        return result;
    }
}
