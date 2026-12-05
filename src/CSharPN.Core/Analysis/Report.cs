using System.Collections;
using System.Text;
using CSharPN.Core;

namespace CSharPN.Analysis;

/// <summary>Integer and multiset bounds of one place (Jensen &amp; Kristensen 2009, Section 9.4).</summary>
/// <param name="Place">The place.</param>
/// <param name="Upper">Best upper integer bound: the maximal number of tokens in any reachable marking.</param>
/// <param name="Lower">Best lower integer bound: the minimal number of tokens in any reachable marking.</param>
/// <param name="UpperMultiset">Best upper multiset bound, as text (for timed places: over colours).</param>
/// <param name="LowerMultiset">Best lower multiset bound, as text (for timed places: over colours).</param>
public sealed record PlaceBounds(IPlace Place, int Upper, int Lower, string UpperMultiset, string LowerMultiset);

/// <summary>
/// The behavioural properties CPN Tools collects in its <em>state space report</em>
/// (Jensen &amp; Kristensen 2009, Chapter 9): statistics, boundedness, home and liveness
/// properties. Home and liveness properties need a complete state space and are null for a
/// partial one.
/// </summary>
public sealed class StateSpaceReport
{
    internal StateSpaceReport(StateSpace space)
    {
        Space      = space;
        Nodes      = space.Nodes.Count;
        Arcs       = space.Arcs.Count;
        IsComplete = space.IsComplete;
        Bounds     = space.Places.Select(space.BoundsOf).ToList();
        DeadMarkings = space.DeadMarkings.ToList();

        var fired = space.Arcs.Select(a => a.Transition).ToHashSet();
        DeadTransitions = space.IsComplete
            ? space.Model.Transitions.Where(t => !fired.Contains(t)).Select(t => t.Name).ToList()
            : null;

        if (space.IsComplete)
        {
            var scc = space.Scc;
            SccNodes = scc.Components.Count;
            SccArcs  = scc.ArcCount;
            HomeMarkings = scc.Terminal.Count == 1 ? scc.Terminal[0].Nodes.ToList() : [];
            LiveTransitions = space.Model.Transitions.Where(space.IsLive).Select(t => t.Name).ToList();
        }
    }

    public StateSpace Space { get; }
    public int  Nodes { get; }
    public int  Arcs { get; }
    public bool IsComplete { get; }
    public int? SccNodes { get; }
    public int? SccArcs { get; }
    public IReadOnlyList<PlaceBounds> Bounds { get; }

    /// <summary>The home markings: reachable from every reachable marking. Empty when there is none.</summary>
    public IReadOnlyList<StateNode>? HomeMarkings { get; }

    public IReadOnlyList<StateNode> DeadMarkings { get; }

    /// <summary>Transitions that never occur (no arc in the state space).</summary>
    public IReadOnlyList<string>? DeadTransitions { get; }

    /// <summary>Transitions that can always occur again, from every reachable marking.</summary>
    public IReadOnlyList<string>? LiveTransitions { get; }

    /// <summary>The report in the layout of the CPN Tools state space report.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"CSharPN State Space Report — {Space.Model.Name}");
        sb.AppendLine();
        sb.AppendLine("Statistics");
        sb.AppendLine("------------------------------------------------------------");
        sb.AppendLine("  State Space");
        sb.AppendLine($"     Nodes:  {Nodes}");
        sb.AppendLine($"     Arcs:   {Arcs}");
        sb.AppendLine($"     Secs:   {Space.Elapsed.TotalSeconds:0.000}");
        sb.AppendLine($"     Status: {Space.Status}");
        if (Space.IsTimed)
            sb.AppendLine($"     Time:   {(Space.TimeEquivalence ? "time equivalence" : "absolute time")}");
        sb.AppendLine();
        sb.AppendLine("  Scc Graph");
        sb.AppendLine($"     Nodes:  {SccNodes?.ToString() ?? "–"}");
        sb.AppendLine($"     Arcs:   {SccArcs?.ToString() ?? "–"}");
        sb.AppendLine();
        sb.AppendLine("Boundedness Properties");
        sb.AppendLine("------------------------------------------------------------");
        var w = Math.Max(20, Bounds.Select(b => b.Place.Name.Length).DefaultIfEmpty(0).Max() + 2);
        sb.AppendLine("  Best Integer Bounds");
        sb.AppendLine($"     {"".PadRight(w)}Upper   Lower");
        foreach (var b in Bounds)
            sb.AppendLine($"     {b.Place.Name.PadRight(w)}{b.Upper,5}   {b.Lower,5}");
        sb.AppendLine();
        sb.AppendLine("  Best Upper Multiset Bounds");
        foreach (var b in Bounds) sb.AppendLine($"     {b.Place.Name.PadRight(w)}{b.UpperMultiset}");
        sb.AppendLine();
        sb.AppendLine("  Best Lower Multiset Bounds");
        foreach (var b in Bounds) sb.AppendLine($"     {b.Place.Name.PadRight(w)}{b.LowerMultiset}");
        sb.AppendLine();
        sb.AppendLine("Home Properties");
        sb.AppendLine("------------------------------------------------------------");
        sb.AppendLine($"  Home Markings: {(HomeMarkings is null ? "– (partial state space)" : Nodes_(HomeMarkings))}");
        sb.AppendLine();
        sb.AppendLine("Liveness Properties");
        sb.AppendLine("------------------------------------------------------------");
        sb.AppendLine($"  Dead Markings: {Nodes_(DeadMarkings)}");
        sb.AppendLine($"  Dead Transition Instances: {Names(DeadTransitions)}");
        sb.AppendLine($"  Live Transition Instances: {Names(LiveTransitions)}");
        return sb.ToString();
    }

    private static string Nodes_(IReadOnlyList<StateNode> nodes) => nodes.Count switch
    {
        0    => "None",
        <= 12 => $"{nodes.Count} [{string.Join(", ", nodes.Select(n => n.Id))}]",
        _    => $"{nodes.Count} [{string.Join(", ", nodes.Take(12).Select(n => n.Id))}, ...]",
    };

    private static string Names(IReadOnlyList<string>? names) => names switch
    {
        null => "– (partial state space)",
        { Count: 0 } => "None",
        _ => string.Join(", ", names),
    };
}

public sealed partial class StateSpace
{
    private SccGraph? _scc;

    /// <summary>The SCC graph (computed on first use).</summary>
    /// <remarks>
    /// Every caller gets the same instance, also when several threads ask for it at once
    /// (test classes sharing a state space run in parallel): components of two different
    /// graphs never compare equal.
    /// </remarks>
    public SccGraph Scc
        => Volatile.Read(ref _scc) ?? Interlocked.CompareExchange(ref _scc, new SccGraph(this), null) ?? _scc!;

    /// <summary>Computes the standard behavioural properties.</summary>
    public StateSpaceReport Report() => new(this);

    /// <summary>Best upper integer bound of <paramref name="place"/>.</summary>
    public int UpperBound(IPlace place) => _nodes.Max(n => n.TokenCount(place));

    /// <summary>Best lower integer bound of <paramref name="place"/>.</summary>
    public int LowerBound(IPlace place) => _nodes.Min(n => n.TokenCount(place));

    /// <summary>
    /// Best upper multiset bound: for each colour, the largest number of tokens of that colour
    /// on <paramref name="place"/> in any reachable marking.
    /// </summary>
    public Multiset<T> UpperMultisetBound<T>(Place<T> place) where T : notnull
    {
        var result = new Dictionary<T, int>();
        foreach (var n in _nodes)
        {
            var m = n.Marking(place);
            foreach (var c in m.DistinctItems())
                result[c] = Math.Max(result.GetValueOrDefault(c), m.Count(c));
        }
        return ToMultiset(result);
    }

    /// <summary>
    /// Best lower multiset bound: for each colour, the smallest number of tokens of that colour
    /// on <paramref name="place"/> in any reachable marking.
    /// </summary>
    public Multiset<T> LowerMultisetBound<T>(Place<T> place) where T : notnull
    {
        Dictionary<T, int>? result = null;
        foreach (var n in _nodes)
        {
            var m = n.Marking(place);
            if (result is null) { result = m.DistinctItems().ToDictionary(c => c, m.Count); continue; }
            foreach (var c in result.Keys.ToList())
            {
                var k = m.Count(c);
                if (k == 0) result.Remove(c); else result[c] = Math.Min(result[c], k);
            }
        }
        return ToMultiset(result ?? []);
    }

    /// <summary>
    /// Best upper multiset bound of a timed place: for each colour, the largest number of
    /// tokens of that colour, whatever their time stamps.
    /// </summary>
    public Multiset<T> UpperMultisetBound<T>(Place<Timed<T>> place) where T : notnull
    {
        var result = new Dictionary<T, int>();
        foreach (var n in _nodes)
        {
            var m = n.Marking(place).Colours();
            foreach (var c in m.DistinctItems())
                result[c] = Math.Max(result.GetValueOrDefault(c), m.Count(c));
        }
        return ToMultiset(result);
    }

    /// <summary>
    /// Best lower multiset bound of a timed place: for each colour, the smallest number of
    /// tokens of that colour, whatever their time stamps.
    /// </summary>
    public Multiset<T> LowerMultisetBound<T>(Place<Timed<T>> place) where T : notnull
    {
        Dictionary<T, int>? result = null;
        foreach (var n in _nodes)
        {
            var m = n.Marking(place).Colours();
            if (result is null) { result = m.DistinctItems().ToDictionary(c => c, m.Count); continue; }
            foreach (var c in result.Keys.ToList())
            {
                var k = m.Count(c);
                if (k == 0) result.Remove(c); else result[c] = Math.Min(result[c], k);
            }
        }
        return ToMultiset(result ?? []);
    }

    private static Multiset<T> ToMultiset<T>(Dictionary<T, int> counts) where T : notnull
    {
        var m = Multiset<T>.Empty;
        foreach (var (c, k) in counts) m = m.Add(c, k);
        return m;
    }

    internal PlaceBounds BoundsOf(IPlace place)
    {
        var i = IndexOf(place);
        int upper = 0, lower = int.MaxValue;
        var max = new Dictionary<object, int>();
        Dictionary<object, int>? min = null;

        foreach (var n in _nodes)
        {
            var counts = new Dictionary<object, int>();
            foreach (var tok in (IEnumerable)n.Key.Markings[i])
            {
                var colour = tok is ITimedToken t ? t.Colour : tok;
                counts[colour] = counts.GetValueOrDefault(colour) + 1;
            }
            var total = counts.Values.Sum();
            upper = Math.Max(upper, total);
            lower = Math.Min(lower, total);
            foreach (var (c, k) in counts) max[c] = Math.Max(max.GetValueOrDefault(c), k);
            if (min is null) min = new Dictionary<object, int>(counts);
            else
                foreach (var c in min.Keys.ToList())
                    if (counts.TryGetValue(c, out var k)) min[c] = Math.Min(min[c], k); else min.Remove(c);
        }
        return new PlaceBounds(place, upper, lower == int.MaxValue ? 0 : lower, Format(max), Format(min ?? []));
    }

    /// <summary>At most this many colours are listed per multiset bound in the report.</summary>
    private const int MaxColoursShown = 8;

    private static string Format(Dictionary<object, int> counts)
    {
        if (counts.Count == 0) return "empty";
        // As Multiset.ToString: canonical colour order, quoted strings, "++" between terms.
        var colours = counts.Keys.ToList();
        colours.Sort(ColourOrder.CompareBoxed);
        var shown = string.Join("++", colours.Take(MaxColoursShown).Select(c => $"{counts[c]}`{Multiset.FormatValue(c)}"));
        return counts.Count <= MaxColoursShown ? shown : $"{shown}++... ({counts.Count} colours)";
    }
}
