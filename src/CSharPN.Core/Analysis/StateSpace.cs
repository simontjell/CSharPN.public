using System.Diagnostics;
using CSharPN.Core;

namespace CSharPN.Analysis;

// ── Options ───────────────────────────────────────────────────────────────────

/// <summary>Options for <see cref="StateSpace.Generate"/>.</summary>
public sealed record StateSpaceOptions
{
    /// <summary>
    /// Stop generating once this many nodes exist. The resulting state space is
    /// <em>partial</em> (<see cref="StateSpace.IsComplete"/> is false). Default 200 000.
    /// A node is always expanded in full, so the last node expanded can take the number of
    /// nodes past the limit by the number of its successors.
    /// </summary>
    public int MaxStates { get; init; } = 200_000;

    /// <summary>
    /// Do not expand nodes at this depth (number of occurrences from the initial marking).
    /// Null (the default) means unlimited. A depth bound makes the state space partial as
    /// soon as something can occur in a node at that depth.
    /// </summary>
    public int? MaxDepth { get; init; }

    /// <summary>Stop generating after this much wall-clock time. Null means unlimited.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// For timed models: identify timed markings that differ only by a shift of the global
    /// clock (the <em>time equivalence method</em>). Time stamps are stored relative to the
    /// clock, and time stamps in the past are stored as 0. This makes the state space of a
    /// cyclic timed model finite whenever its untimed behaviour is. Sound as long as no
    /// inscription reads the absolute value of the clock. Default true.
    /// </summary>
    public bool TimeEquivalence { get; init; } = true;

    /// <summary>
    /// Let every binding element occur twice from the same marking and compare the results.
    /// A difference means an inscription is not a function of its binding — it reads a
    /// random number, the wall clock, or mutable state — and the state space would not be
    /// the state space of the model. Doubles the cost of generation. Default false.
    /// </summary>
    public bool CheckDeterminism { get; init; }

    /// <summary>Cooperative cancellation of the generation.</summary>
    public CancellationToken CancellationToken { get; init; }
}

// ── Nodes and arcs ────────────────────────────────────────────────────────────

/// <summary>
/// A node of the state space: a reachable marking (for timed models, a timed marking).
/// Nodes are numbered from 1 in the order in which the breadth-first generation discovers
/// them, so the <see cref="Depth"/> of a node is the length of a shortest occurrence
/// sequence leading to it, and node 1 is the initial marking.
/// </summary>
public sealed class StateNode
{
    internal readonly StateKey Key;
    internal readonly List<StateArc> Out = [];
    internal readonly List<StateArc> In  = [];
    private CpnState? _state;

    internal StateNode(StateSpace space, int id, StateKey key, int depth, StateArc? parent)
    {
        Space  = space;
        Id     = id;
        Key    = key;
        Depth  = depth;
        Parent = parent;
    }

    /// <summary>The state space this node belongs to.</summary>
    public StateSpace Space { get; }

    /// <summary>Node number, starting at 1 for the initial marking.</summary>
    public int Id { get; }

    /// <summary>Length of a shortest occurrence sequence from the initial marking to this node.</summary>
    public int Depth { get; }

    /// <summary>The arc by which the generation first reached this node (null for the initial node).</summary>
    public StateArc? Parent { get; internal set; }

    /// <summary>
    /// The global clock of the timed marking. Under time equivalence every node is stored
    /// relative to its own clock, so this is 0 and time stamps are relative to "now".
    /// Always 0 for untimed models.
    /// </summary>
    public CpnTime Clock => new(Key.Clock);

    /// <summary>True when the successors of this node have been computed.</summary>
    public bool IsExpanded { get; internal set; }

    /// <summary>A dead marking: expanded, and no binding element is enabled (now or later).</summary>
    public bool IsDead => IsExpanded && Out.Count == 0;

    /// <summary>
    /// The outgoing arcs (occurring binding elements). Empty for a node that is not expanded:
    /// what can occur there is not known yet (see <see cref="IsExpanded"/>).
    /// </summary>
    public IReadOnlyList<StateArc> Outgoing { get { NoteSuccessorsRead(); return Out; } }

    /// <summary>The incoming arcs.</summary>
    public IReadOnlyList<StateArc> Incoming => In;

    /// <summary>The distinct immediate successors.</summary>
    public IEnumerable<StateNode> Successors { get { NoteSuccessorsRead(); return Out.Select(a => a.Target).Distinct(); } }

    /// <summary>The marking of <paramref name="place"/> in this node, typed by its colour set.</summary>
    public Multiset<T> Marking<T>(Place<T> place) where T : notnull
        => (Multiset<T>)Key.Markings[Space.IndexOf(place)];

    /// <summary>
    /// The marking of <paramref name="place"/> in this node as text, one term per colour
    /// (<c>2`a</c>, <c>1`b</c>); empty for an empty marking. For displays.
    /// </summary>
    public IReadOnlyList<string> MarkingTerms(IPlace place)
    {
        int i = Space.IndexOf(place);
        return ((IPlaceInternal)Space.Places[i]).TermsOf(Key.Markings[i]);
    }

    /// <summary>Total number of tokens on <paramref name="place"/> in this node.</summary>
    public int TokenCount(IPlace place)
        => ((System.Collections.IEnumerable)Key.Markings[Space.IndexOf(place)]).Cast<object>().Count();

    /// <summary>True when some binding element of <paramref name="transitionName"/> can occur next.</summary>
    public bool CanOccur(string transitionName)
    {
        NoteSuccessorsRead();
        return Out.Any(a => a.Transition.Name == transitionName);
    }

    // A predicate that reads the successors of an unexpanded node gets "nothing can occur",
    // which is not known to be true. The property queries use this to leave such a node
    // undecided instead of reporting it as a violation or a witness.
    [ThreadStatic] private static bool _unknownSuccessorsRead;

    private void NoteSuccessorsRead()
    {
        if (!IsExpanded) _unknownSuccessorsRead = true;
    }

    /// <summary>
    /// Evaluates <paramref name="test"/>; null when it read the successors of an unexpanded
    /// node, so that its answer is not known to be right.
    /// </summary>
    internal static bool? Decide(Func<bool> test)
    {
        bool outer = _unknownSuccessorsRead;
        _unknownSuccessorsRead = false;
        try
        {
            bool answer = test();
            return _unknownSuccessorsRead ? null : answer;
        }
        finally
        {
            _unknownSuccessorsRead = outer || _unknownSuccessorsRead;
        }
    }

    /// <summary>The marking as a <see cref="CpnState"/> (can be restored with <see cref="CpnModel.SetState"/>).</summary>
    public CpnState State => _state ??= Space.ToCpnState(Key);

    /// <summary>Multi-line listing of the non-empty places.</summary>
    public string Describe(string indent = "  ")
    {
        var lines = new List<string>();
        for (int i = 0; i < Space.Places.Count; i++)
        {
            var m = Key.Markings[i];
            if (((System.Collections.IEnumerable)m).Cast<object>().Any())
                lines.Add($"{indent}{Space.Places[i].Name}: {m}");
        }
        return lines.Count == 0 ? indent + "(all places empty)" : string.Join(Environment.NewLine, lines);
    }

    public override string ToString() => $"#{Id}";
}

/// <summary>
/// An arc of the state space: the occurrence of a binding element <c>(t, b)</c> in the
/// marking of <see cref="Source"/>, leading to the marking of <see cref="Target"/>.
/// </summary>
public sealed class StateArc
{
    internal StateArc(int id, StateNode source, StateNode target, BindingSnapshot binding, int delay)
    {
        Id      = id;
        Source  = source;
        Target  = target;
        Binding = binding;
        Delay   = delay;
    }

    /// <summary>Arc number, starting at 1.</summary>
    public int Id { get; }
    public StateNode Source { get; }
    public StateNode Target { get; }

    /// <summary>The binding <c>b</c> of the binding element.</summary>
    public BindingSnapshot Binding { get; }

    /// <summary>The transition <c>t</c> of the binding element.</summary>
    public Transition Transition => Binding.Transition;

    /// <summary>
    /// Timed models: how far the global clock advanced before the binding element occurred
    /// (0 when it was enabled in the source marking right away).
    /// </summary>
    public int Delay { get; }

    /// <summary>The value the binding assigns to <paramref name="variable"/>.</summary>
    public T Get<T>(Var<T> variable) where T : notnull => Binding.Get(variable);

    public override string ToString() => $"{Transition.Name} <{Binding}>";
}

// ── Internal state key ────────────────────────────────────────────────────────

/// <summary>A marking as an array of boxed multisets in place order, plus the clock; hashed once.</summary>
internal sealed class StateKey : IEquatable<StateKey>
{
    public readonly object[] Markings;
    public readonly int      Clock;
    private readonly int     _hash;

    public StateKey(object[] markings, int clock)
    {
        Markings = markings;
        Clock    = clock;
        var h = new HashCode();
        h.Add(clock);
        foreach (var m in markings) h.Add(m.GetHashCode());
        _hash = h.ToHashCode();
    }

    public bool Equals(StateKey? other)
    {
        if (other is null || other._hash != _hash || other.Clock != Clock) return false;
        for (int i = 0; i < Markings.Length; i++)
            if (!Markings[i].Equals(other.Markings[i])) return false;
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as StateKey);
    public override int GetHashCode() => _hash;
}

// ── Exceptions ────────────────────────────────────────────────────────────────

/// <summary>
/// An inscription threw while the state space was generated. Since the generation visits
/// every reachable marking, this is a reachable run-time error of the model; the
/// <see cref="Trace"/> leads from the initial marking to the binding element that failed.
/// </summary>
public sealed class StateSpaceException : Exception
{
    /// <summary>Occurrence sequence to the marking in which the failing binding element was enabled.</summary>
    public Trace Trace { get; }

    /// <summary>The binding element that failed.</summary>
    public string BindingElement { get; }

    internal StateSpaceException(string message, Trace trace, string bindingElement, Exception? inner = null)
        : base(message + Environment.NewLine + trace, inner)
    {
        Trace          = trace;
        BindingElement = bindingElement;
    }
}

// ── The state space ───────────────────────────────────────────────────────────

/// <summary>
/// The state space (occurrence graph, reachability graph) of a CPN model: a directed graph
/// with a node for each reachable marking and an arc for each occurring binding element
/// (Jensen &amp; Kristensen 2009, Chapter 9). For timed models the nodes are timed markings
/// and the clock advances as in the simulator (Chapter 10).
/// </summary>
/// <remarks>
/// <para>
/// Generate with <see cref="Generate"/>. The generation is breadth-first, so the first node
/// found to satisfy a predicate is one at minimal depth, and counterexamples are shortest.
/// </para>
/// <para>
/// Generation drives the model itself: it restores markings with
/// <see cref="CpnModel.SetState"/>, asks every transition for its enabled bindings and
/// lets them occur. The model's marking (and clock) is restored when generation ends.
/// The initial node is the model's <em>current</em> marking, so a state space can also be
/// generated from a marking reached by simulation.
/// </para>
/// </remarks>
public sealed partial class StateSpace
{
    private readonly List<StateNode> _nodes = [];
    private readonly List<StateArc>  _arcs  = [];
    private readonly Dictionary<StateKey, StateNode> _index = [];
    private readonly Dictionary<IPlace, int> _placeIndex = new(ReferenceEqualityComparer.Instance);

    private StateSpace(CpnModel model, StateSpaceOptions options)
    {
        Model   = model;
        Options = options;
        Places  = model.Places;
        for (int i = 0; i < Places.Count; i++) _placeIndex[Places[i]] = i;
        // A model is timed when it has timed places; a hierarchical model need not be.
        IsTimed         = Places.Cast<IPlaceInternal>().Any(p => p.IsTimed);
        TimeEquivalence = IsTimed && options.TimeEquivalence;
    }

    /// <summary>The model the state space was generated from.</summary>
    public CpnModel Model { get; }

    public StateSpaceOptions Options { get; }

    /// <summary>The places of the model, in the order used by the nodes.</summary>
    public IReadOnlyList<IPlace> Places { get; }

    /// <summary>True for timed models.</summary>
    public bool IsTimed { get; }

    /// <summary>True when nodes are timed markings up to a shift of the clock.</summary>
    public bool TimeEquivalence { get; }

    public IReadOnlyList<StateNode> Nodes => _nodes;
    public IReadOnlyList<StateArc>  Arcs  => _arcs;

    /// <summary>Node 1: the marking the model was in when the generation started.</summary>
    public StateNode Initial => _nodes[0];

    /// <summary>
    /// True when every node was expanded: the graph contains every reachable marking. Only
    /// then are negative answers (unreachability, liveness, home and dead-marking properties)
    /// conclusive.
    /// </summary>
    public bool IsComplete { get; private set; }

    /// <summary>Why the generation stopped (e.g. "Full", "MaxStates (1000) reached").</summary>
    public string Status { get; private set; } = "";

    /// <summary>Time spent generating.</summary>
    public TimeSpan Elapsed { get; private set; }

    /// <summary>The dead markings: nodes without successors.</summary>
    public IEnumerable<StateNode> DeadMarkings => _nodes.Where(n => n.IsDead);

    /// <summary>Node with the given number (1-based), as in CPN Tools.</summary>
    public StateNode this[int id] => _nodes[id - 1];

    internal int IndexOf(IPlace place)
    {
        if (_placeIndex.TryGetValue(place, out var i)) return i;
        for (int j = 0; j < Places.Count; j++)
            if (Places[j].Name == place.Name) return j;
        throw new KeyNotFoundException($"Place '{place.Name}' is not a place of model '{Model.Name}'.");
    }

    internal CpnState ToCpnState(StateKey key)
    {
        var d = new Dictionary<IPlace, object>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < Places.Count; i++) d[Places[i]] = key.Markings[i];
        // The state of a timed model is its marking together with the clock.
        return new CpnState(d, Model is TimedCpnModel ? new CpnTime(key.Clock) : null);
    }

    // ── Generation ────────────────────────────────────────────────────────────

    /// <summary>
    /// Generates the state space of <paramref name="model"/> from its current marking.
    /// </summary>
    /// <exception cref="StateSpaceException">
    /// An inscription threw in a reachable marking, or (with
    /// <see cref="StateSpaceOptions.CheckDeterminism"/>) an occurrence was not reproducible.
    /// </exception>
    public static StateSpace Generate(CpnModel model, StateSpaceOptions? options = null)
    {
        options ??= new StateSpaceOptions();
        if (options.MaxStates < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxStates must be at least 1.");

        lock (model.SyncRoot)
        {
            var space = new StateSpace(model, options);
            var timed = model as TimedCpnModel;
            var savedState = model.GetState();
            var savedClock = timed?.GlobalClock ?? CpnTime.Zero;
            var sw = Stopwatch.StartNew();
            try
            {
                space.Explore(timed, sw);
            }
            finally
            {
                model.SetState(savedState);
                timed?.SetClock(savedClock);
                space.Elapsed = sw.Elapsed;
            }
            return space;
        }
    }

    /// <summary>
    /// Starts a state space that is explored on demand: it holds only the initial node, the
    /// model's current marking, which is not yet expanded. Call <see cref="Expand"/> to add
    /// the successors of a node. Expanding every node gives the same graph as
    /// <see cref="Generate"/>, though possibly with other node numbers.
    /// </summary>
    public static StateSpace Start(CpnModel model, StateSpaceOptions? options = null)
    {
        lock (model.SyncRoot)
        {
            var space = new StateSpace(model, options ?? new StateSpaceOptions());
            var clock = (model as TimedCpnModel)?.GlobalClock ?? CpnTime.Zero;
            space.AddNode(space.Capture(space.InternalPlaces, clock), depth: 0, parent: null, out _);
            space.UpdateStatus(stop: null);
            return space;
        }
    }

    /// <summary>
    /// Expands <paramref name="node"/>: computes the binding elements enabled in its marking
    /// and adds an arc for each, to a new node or to the node that already holds the
    /// resulting marking. Returns the nodes that were added. Does nothing for a node that is
    /// already expanded. The model's marking and clock are left as they were.
    /// </summary>
    /// <exception cref="StateSpaceException">An inscription threw in the node's marking.</exception>
    public IReadOnlyList<StateNode> Expand(StateNode node)
    {
        if (!ReferenceEquals(node.Space, this))
            throw new ArgumentException("The node belongs to another state space.", nameof(node));
        if (node.IsExpanded) return [];

        lock (Model.SyncRoot)
        {
            var timed = Model as TimedCpnModel;
            var savedState = Model.GetState();
            var savedClock = timed?.GlobalClock ?? CpnTime.Zero;
            try
            {
                var added = ExpandNode(InternalPlaces, timed, node);
                _scc = null;   // the SCC graph was computed for a smaller graph
                UpdateStatus(stop: null);
                return added;
            }
            finally
            {
                Model.SetState(savedState);
                timed?.SetClock(savedClock);
            }
        }
    }

    private IPlaceInternal[] InternalPlaces => _internalPlaces ??= Places.Cast<IPlaceInternal>().ToArray();
    private IPlaceInternal[]? _internalPlaces;

    private void UpdateStatus(string? stop)
    {
        IsComplete = stop is null && _nodes.All(n => n.IsExpanded);
        Status     = IsComplete ? "Full" : $"Partial – {stop ?? "explored on demand"}";
    }

    private void Explore(TimedCpnModel? timed, Stopwatch sw)
    {
        var places = InternalPlaces;
        var clock0 = timed?.GlobalClock ?? CpnTime.Zero;
        AddNode(Capture(places, clock0), depth: 0, parent: null, out _);

        var queue = new Queue<StateNode>();
        queue.Enqueue(_nodes[0]);
        string? stop = null;

        while (queue.Count > 0)
        {
            Options.CancellationToken.ThrowIfCancellationRequested();
            if (Options.Timeout is { } limit && sw.Elapsed > limit) { stop = $"Timeout ({limit}) reached"; break; }

            var node = queue.Dequeue();
            if (Options.MaxDepth is { } maxDepth && node.Depth >= maxDepth)
            {
                // A node at the bound is left unexpanded only if something can occur there:
                // a dead marking has no successors to leave out.
                if (Enabled(places, timed, node, out _, out _).Count == 0) node.IsExpanded = true;
                else stop ??= $"MaxDepth ({maxDepth}) reached";
                continue;
            }

            var added = ExpandNode(places, timed, node);
            if (added.Count > 0 && _nodes.Count >= Options.MaxStates) { stop = $"MaxStates ({Options.MaxStates}) reached"; break; }
            foreach (var target in added) queue.Enqueue(target);
        }

        UpdateStatus(stop);
    }

    /// <summary>
    /// Adds the successors of <paramref name="node"/> and marks it expanded. Changes the
    /// model's marking and clock; the caller restores them. Returns the new nodes.
    /// </summary>
    private List<StateNode> ExpandNode(IPlaceInternal[] places, TimedCpnModel? timed, StateNode node)
    {
        var enabled = Enabled(places, timed, node, out var now, out var delay);

        var added = new List<StateNode>();
        foreach (var binding in enabled)
        {
            var targetKey = Occur(places, timed, node, binding, now);
            if (Options.CheckDeterminism)
            {
                var again = Occur(places, timed, node, binding, now);
                if (!again.Equals(targetKey))
                    throw new StateSpaceException(
                        $"The occurrence of {Describe(binding)} is not deterministic: letting it occur twice in " +
                        $"marking {node} gave different markings ({DescribeDifference(targetKey, again)}). " +
                        "An inscription depends on something other than its binding (random numbers, the wall " +
                        "clock, mutable state); the state space would not be that of the model.",
                        PathTo(node), Describe(binding));
            }

            var target = AddNode(targetKey, node.Depth + 1, parent: null, out var isNew);
            var arc = new StateArc(_arcs.Count + 1, node, target, binding, delay);
            _arcs.Add(arc);
            node.Out.Add(arc);
            target.In.Add(arc);
            if (isNew)
            {
                target.Parent = arc;
                added.Add(target);
            }
        }
        node.IsExpanded = true;
        return added;
    }

    /// <summary>
    /// Restores the marking of <paramref name="node"/> and returns the binding elements
    /// enabled in it, advancing the clock to the first time at which there are any.
    /// </summary>
    private List<BindingSnapshot> Enabled(
        IPlaceInternal[] places, TimedCpnModel? timed, StateNode node, out CpnTime now, out int delay)
    {
        Restore(places, timed, node.Key, node.Key.Clock);
        var clock = timed?.GlobalClock ?? CpnTime.Zero;
        var enabled = EnabledBindings(node);
        while (enabled.Count == 0 && timed is not null)
        {
            var next = timed.GetNextReadyTime(timed.GlobalClock);
            if (next is null) break;
            timed.SetClock(next.Value);
            enabled = EnabledBindings(node);
        }
        now   = timed?.GlobalClock ?? CpnTime.Zero;
        delay = now - clock;
        return enabled;
    }

    private List<BindingSnapshot> EnabledBindings(StateNode node)
    {
        var result = new List<BindingSnapshot>();
        foreach (var t in Model.Transitions)
        {
            try
            {
                result.AddRange(t.GetEnabledBindings());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new StateSpaceException(
                    $"Computing the enabled bindings of transition '{t.Name}' threw in marking {node}: {ex.Message}",
                    PathTo(node), t.Name, ex);
            }
        }
        return result;
    }

    private StateKey Occur(IPlaceInternal[] places, TimedCpnModel? timed, StateNode node, BindingSnapshot binding, CpnTime now)
    {
        Restore(places, timed, node.Key, now.Value);
        try
        {
            binding.Transition.Fire(binding);
        }
        catch (Exception ex)
        {
            throw new StateSpaceException(
                $"The occurrence of {Describe(binding)} threw in marking {node}: {ex.Message}",
                PathTo(node), Describe(binding), ex);
        }
        return Capture(places, now);
    }

    private StateKey Capture(IPlaceInternal[] places, CpnTime clock)
    {
        var markings = new object[places.Length];
        for (int i = 0; i < places.Length; i++)
        {
            var m = places[i].GetMarkingObject();
            markings[i] = TimeEquivalence ? places[i].NormaliseTime(m, clock) : m;
        }
        return new StateKey(markings, TimeEquivalence ? 0 : clock.Value);
    }

    private static void Restore(IPlaceInternal[] places, TimedCpnModel? timed, StateKey key, int clock)
    {
        for (int i = 0; i < places.Length; i++) places[i].SetMarkingObject(key.Markings[i]);
        timed?.SetClock(new CpnTime(clock));
    }

    private StateNode AddNode(StateKey key, int depth, StateArc? parent, out bool isNew)
    {
        if (_index.TryGetValue(key, out var existing)) { isNew = false; return existing; }
        var node = new StateNode(this, _nodes.Count + 1, key, depth, parent);
        _nodes.Add(node);
        _index[key] = node;
        isNew = true;
        return node;
    }

    private static string Describe(BindingSnapshot b) => $"({b.Transition.Name}, <{b}>)";

    private string DescribeDifference(StateKey a, StateKey b)
    {
        var diffs = new List<string>();
        for (int i = 0; i < Places.Count; i++)
            if (!a.Markings[i].Equals(b.Markings[i]))
                diffs.Add($"{Places[i].Name}: {a.Markings[i]} vs. {b.Markings[i]}");
        if (a.Clock != b.Clock) diffs.Add($"clock: {a.Clock} vs. {b.Clock}");
        return string.Join("; ", diffs);
    }
}
