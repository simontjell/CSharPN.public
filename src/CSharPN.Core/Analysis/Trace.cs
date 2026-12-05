using System.Text;
using CSharPN.Core;

namespace CSharPN.Analysis;

/// <summary>
/// An occurrence sequence through the state space — a counterexample or a witness.
/// It starts in <see cref="Start"/> and consists of <see cref="Steps"/>. A <em>lasso</em>
/// (an infinite behaviour) additionally has a <see cref="LoopStart"/>: after the last
/// step the sequence returns to the source of <c>Steps[LoopStart]</c> and repeats forever.
/// </summary>
public sealed class Trace
{
    internal Trace(StateNode start, IReadOnlyList<StateArc> steps, int? loopStart = null)
    {
        Start     = start;
        Steps     = steps;
        LoopStart = loopStart;
    }

    /// <summary>The first node of the sequence (usually the initial marking).</summary>
    public StateNode Start { get; }

    /// <summary>The occurring binding elements, in order.</summary>
    public IReadOnlyList<StateArc> Steps { get; }

    /// <summary>Index into <see cref="Steps"/> where the repeated part of a lasso begins; null for a finite sequence.</summary>
    public int? LoopStart { get; }

    /// <summary>The last node of the sequence.</summary>
    public StateNode End => Steps.Count == 0 ? Start : Steps[^1].Target;

    /// <summary>True for a finite sequence that ends in a dead marking.</summary>
    public bool EndsInDeadMarking => LoopStart is null && End.IsDead;

    /// <summary>The nodes visited, starting with <see cref="Start"/>.</summary>
    public IEnumerable<StateNode> Nodes => Steps.Select(s => s.Target).Prepend(Start);

    /// <summary>The transition names of the steps, e.g. for concise assertions on a counterexample.</summary>
    public IReadOnlyList<string> TransitionNames => Steps.Select(s => s.Transition.Name).ToList();

    /// <summary>
    /// Replays the sequence on <paramref name="model"/> — typically a fresh instance of the
    /// model the state space was generated from — starting from its current marking, so the
    /// counterexample can be stepped through in a debugger or the visualiser.
    /// </summary>
    /// <returns>The binding elements of <paramref name="model"/> that occurred, in order.</returns>
    public IReadOnlyList<BindingSnapshot> Replay(CpnModel model)
    {
        var timed = model as TimedCpnModel;
        var fired = new List<BindingSnapshot>();
        foreach (var step in Steps)
        {
            var t = model.Transitions.Single(x => x.Name == step.Transition.Name);
            // Finding the binding and letting it occur is one unit: another driver of the
            // model (a visualizer, an API host) must not step in between.
            lock (model.SyncRoot)
            {
                BindingSnapshot? match = null;
                for (int guard = 0; match is null; guard++)
                {
                    match = t.GetEnabledBindings().FirstOrDefault(b => SameValues(b, step.Binding));
                    if (match is not null || timed is null) break;
                    var next = timed.GetNextReadyTime(timed.GlobalClock);
                    if (next is null || guard > 100_000) break;
                    timed.SetClock(next.Value);
                }
                if (match is null)
                    throw new InvalidOperationException(
                        $"Cannot replay step {fired.Count + 1} ({step}): the binding element is not enabled in the model.");
                t.Fire(match);
                fired.Add(match);
            }
        }
        return fired;
    }

    private static bool SameValues(BindingSnapshot a, BindingSnapshot b)
        => a.Values.Count == b.Values.Count
           && a.Values.All(kv => b.Values.TryGetValue(kv.Key, out var v) && Equals(kv.Value, v));

    /// <summary>
    /// Formats the sequence as a numbered list of binding elements. For timed models each
    /// step shows the model time at which it occurs, counted from the start of the trace.
    /// The marking of the last node is listed at the end.
    /// </summary>
    public override string ToString()
    {
        var sb    = new StringBuilder();
        var timed = Start.Space.IsTimed;
        var width = Math.Max(10, Steps.Select(s => s.Transition.Name.Length).DefaultIfEmpty(0).Max());
        long time = Start.Clock.Value;

        sb.AppendLine($"  {Start}{(Start.Id == 1 ? " (initial marking)" : "")}");
        for (int i = 0; i < Steps.Count; i++)
        {
            var s = Steps[i];
            time += s.Delay;
            if (LoopStart == i) sb.AppendLine("  ┌─ cycle ─────────────");
            var prefix = LoopStart is not null && i >= LoopStart ? "  │" : "   ";
            var name   = s.Transition.Name.PadRight(width);
            var at     = timed ? $"  @{time}" : "";
            sb.AppendLine($"{prefix}{i + 1,3}. {name} <{s.Binding}>{at}  → {s.Target}");
        }
        if (LoopStart is not null)
            sb.AppendLine($"  └─ back to {Steps[LoopStart.Value].Source}, repeating forever");
        else if (End.IsDead)
            sb.AppendLine($"  {End} is a dead marking.");

        sb.AppendLine($"  Marking of {End}:");
        sb.Append(End.Describe("    "));
        return sb.ToString();
    }
}

public sealed partial class StateSpace
{
    // ── Paths ─────────────────────────────────────────────────────────────────

    /// <summary>A shortest occurrence sequence from the initial marking to <paramref name="node"/>.</summary>
    public Trace PathTo(StateNode node)
    {
        var steps = new List<StateArc>();
        for (var n = node; n.Parent is not null; n = n.Parent.Source) steps.Add(n.Parent);
        steps.Reverse();
        return new Trace(Initial, steps);
    }

    /// <summary>
    /// A shortest occurrence sequence from <paramref name="from"/> to a node satisfying
    /// <paramref name="target"/>, using only nodes allowed by <paramref name="within"/>
    /// (the target itself need not be allowed). Null when there is none.
    /// </summary>
    public Trace? FindPath(StateNode from, Func<StateNode, bool> target, Func<StateNode, bool>? within = null)
    {
        var steps = FindSteps(from, target, within);
        return steps is null ? null : new Trace(from, steps);
    }

    internal List<StateArc>? FindSteps(StateNode from, Func<StateNode, bool> target, Func<StateNode, bool>? within = null)
    {
        if (target(from)) return [];
        var via   = new Dictionary<StateNode, StateArc>();
        var seen  = new HashSet<StateNode> { from };
        var queue = new Queue<StateNode>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (n != from && within is not null && !within(n)) continue;
            foreach (var a in n.Out)
            {
                if (!seen.Add(a.Target)) continue;
                via[a.Target] = a;
                if (target(a.Target))
                {
                    var steps = new List<StateArc>();
                    for (var m = a.Target; m != from; m = via[m].Source) steps.Add(via[m]);
                    steps.Reverse();
                    return steps;
                }
                queue.Enqueue(a.Target);
            }
        }
        return null;
    }

    /// <summary>
    /// From <paramref name="from"/>, follows successors inside <paramref name="inside"/> (a set
    /// in which every node is dead or has a successor in the set, such as a solution of EG)
    /// until the path either reaches a dead marking or closes a cycle. Returns the steps and
    /// the index at which the cycle starts (null for a dead end).
    /// </summary>
    internal (List<StateArc> Steps, int? LoopStart) Lasso(StateNode from, bool[] inside)
    {
        var steps    = new List<StateArc>();
        var position = new Dictionary<StateNode, int> { [from] = 0 };
        var n = from;
        while (true)
        {
            // Prefer a successor already on the path: closes the cycle as early as possible.
            var arcs = n.Out.Where(a => inside[a.Target.Id - 1]).ToList();
            if (arcs.Count == 0) return (steps, null);
            var back = arcs.FirstOrDefault(a => position.ContainsKey(a.Target));
            var next = back ?? arcs[0];
            steps.Add(next);
            if (position.TryGetValue(next.Target, out var loop)) return (steps, loop);
            position[next.Target] = steps.Count;
            n = next.Target;
        }
    }
}
