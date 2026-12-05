using CSharPN.Analysis;

namespace CSharPN.Visualizer.Layout;

/// <summary>A node of the drawn state graph: a marking, at the centre (X, Y) of its box.</summary>
/// <param name="Expanded">
/// False for a marking that was found but whose successors are not computed yet; it is drawn
/// faded and a click expands it.
/// </param>
public sealed record StateGraphNode(int Id, double X, double Y, bool Expanded, bool Dead, bool Initial);

/// <summary>An arc of the drawn state graph: the occurrence of one binding element.</summary>
/// <param name="Path">SVG path data, ending at the border of the target node.</param>
/// <param name="Title">The full binding element, for the tooltip.</param>
public sealed record StateGraphArc(
    int Id, int From, int To, string Label, string Title, string Path, double LabelX, double LabelY);

public sealed record StateGraphDrawing(
    IReadOnlyList<StateGraphNode> Nodes, IReadOnlyList<StateGraphArc> Arcs, double Width, double Height);

/// <summary>
/// Lays out the explored part of a state space as a layered graph, left to right from the
/// initial marking, with the same Sugiyama pipeline as the net itself (<see cref="LayoutEngine"/>).
/// </summary>
public static class StateGraphLayout
{
    public const double NodeW = 64;
    public const double NodeH = 34;

    private const int    MaxLabelChars = 38;
    private const double LabelCharW    = 6.3;   // 11px monospace
    private const double LoopStep      = 24;    // height added by each self-loop
    private const double ArrowLength   = 9;

    public static StateGraphDrawing Compute(StateSpace space)
    {
        static string Id(StateNode n) => n.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var selfLoops = space.Arcs.Where(a => ReferenceEquals(a.Source, a.Target))
            .GroupBy(a => a.Source.Id).ToDictionary(g => g.Key, g => g.ToList());

        // A node with self-loops reserves room for them above (and, being centred, below).
        var specs = space.Nodes.Select(n =>
        {
            double loops = selfLoops.TryGetValue(n.Id, out var l) ? l.Count * LoopStep + 14 : 0;
            return new LayoutNodeSpec(Id(n), Id(n), IsPlace: false, NodeW, NodeH + 2 * loops);
        }).ToList();

        var drawn = space.Arcs.Where(a => !ReferenceEquals(a.Source, a.Target)).ToList();
        var edges = drawn.Select(a => (Id(a.Source), Id(a.Target))).ToList();

        // The layers must leave room for the arc labels between them.
        int longest = space.Arcs.Count == 0 ? 0 : space.Arcs.Max(a => Math.Min(Label(a).Length, MaxLabelChars));
        var options = LayoutOptions.Default with
        {
            LayerGap = Math.Clamp(longest * LabelCharW + 60, 140, 340),
            NodeGap  = 26,
            DoubleArcOffset = 18,
            Bipartite = false,
        };
        var layout = LayoutEngine.Compute(
            specs, edges, new HashSet<string> { Id(space.Initial) }, minW: 300, minH: 200, options);

        var pos = layout.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var nodes = space.Nodes.Select(n =>
        {
            var (x, y) = pos[Id(n)];
            return new StateGraphNode(n.Id, x, y, n.IsExpanded, n.IsDead, ReferenceEquals(n, space.Initial));
        }).ToList();

        // The layout numbers parallel arcs (same source and target) in the order given.
        var routes = layout.Arcs.ToDictionary(a => a.Key);
        var seen = new Dictionary<(string, string), int>();
        // Arcs between the same two nodes, in either direction, are drawn side by side.
        var pairSize = drawn.GroupBy(a => Pair(a)).ToDictionary(g => g.Key, g => g.Count());
        var pairSeen = new Dictionary<(int, int), int>();

        // Labels of the arcs leaving one node are spread along their arcs, so that they do
        // not all sit at the same distance from it, where the arcs are still close together.
        var outSeen = new Dictionary<int, int>();
        var outSize = drawn.GroupBy(a => a.Source.Id).ToDictionary(g => g.Key, g => g.Count());

        var arcs = new List<StateGraphArc>();
        foreach (var a in drawn)
        {
            int k = outSeen.GetValueOrDefault(a.Source.Id);
            outSeen[a.Source.Id] = k + 1;
            int n = outSize[a.Source.Id];
            double along = n == 1 ? 0.5 : 0.34 + 0.32 * k / (n - 1);

            var key = (Id(a.Source), Id(a.Target));
            int index = seen.GetValueOrDefault(key);
            seen[key] = index + 1;
            routes.TryGetValue(LayoutArc.MakeKey(key.Item1, key.Item2, index), out var route);

            int nth = pairSeen.GetValueOrDefault(Pair(a));
            pairSeen[Pair(a)] = nth + 1;
            // Offset to the left of the direction "smaller id → larger id", so opposite arcs part.
            double lane = (nth - (pairSize[Pair(a)] - 1) / 2.0) * 22 * (a.Source.Id < a.Target.Id ? 1 : -1);

            var (path, lx, ly) = Route(pos[key.Item1], pos[key.Item2], route?.Waypoints ?? [], lane, along);
            arcs.Add(new StateGraphArc(a.Id, a.Source.Id, a.Target.Id, Short(Label(a)), Label(a), path, lx, ly));
        }

        foreach (var (nodeId, loops) in selfLoops)
        {
            var (x, y) = pos[nodeId.ToString(System.Globalization.CultureInfo.InvariantCulture)];
            for (int i = 0; i < loops.Count; i++)
            {
                double top = y - NodeH / 2, rise = (i + 1) * LoopStep + 8, half = 12 + i * 6;
                string path = $"M {F(x - 10)} {F(top)} C {F(x - half - 16)} {F(top - rise)}, " +
                              $"{F(x + half + 16)} {F(top - rise)}, {F(x + 10)} {F(top - 1)}";
                arcs.Add(new StateGraphArc(loops[i].Id, nodeId, nodeId, Short(Label(loops[i])), Label(loops[i]),
                    path, x, top - rise * 0.75 - 4));
            }
        }

        return new StateGraphDrawing(nodes, arcs, layout.Width, layout.Height);
    }

    private static (int, int) Pair(StateArc a)
        => (Math.Min(a.Source.Id, a.Target.Id), Math.Max(a.Source.Id, a.Target.Id));

    /// <summary>The binding element, with the time that passes before it can occur.</summary>
    public static string Label(StateArc a)
    {
        var binding = a.Binding.ToString();
        var text = string.IsNullOrEmpty(binding) ? a.Transition.Name : $"{a.Transition.Name} <{binding}>";
        return a.Delay > 0 ? $"{text} @+{a.Delay}" : text;
    }

    private static string Short(string label)
        => label.Length <= MaxLabelChars ? label : label[..(MaxLabelChars - 1)] + "…";

    /// <summary>
    /// The path from the border of the source box to the border of the target box: through the
    /// layout's waypoints when it has any (long arcs, parallel arcs), otherwise a line, bowed
    /// sideways by <paramref name="lane"/>. Also returns where the label goes: the fraction
    /// <paramref name="along"/> of the way for a direct arc, the middle waypoint otherwise.
    /// </summary>
    private static (string Path, double LabelX, double LabelY) Route(
        (double X, double Y) from, (double X, double Y) to, IReadOnlyList<(double X, double Y)> waypoints, double lane,
        double along)
    {
        if (waypoints.Count > 0)
        {
            var first = waypoints[0];
            var last  = waypoints[^1];
            var (sx, sy) = LayoutEngine.RectBorderPoint(from.X, from.Y, NodeW, NodeH, first.X, first.Y);
            var (ex, ey) = Pullback(LayoutEngine.RectBorderPoint(to.X, to.Y, NodeW, NodeH, last.X, last.Y), last);
            var sb = new System.Text.StringBuilder($"M {F(sx)} {F(sy)}");
            foreach (var (wx, wy) in waypoints) sb.Append($" L {F(wx)} {F(wy)}");
            sb.Append($" L {F(ex)} {F(ey)}");
            var mid = waypoints[waypoints.Count / 2];
            return (sb.ToString(), mid.X, mid.Y - 6);
        }

        double dx = to.X - from.X, dy = to.Y - from.Y, len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return ("", from.X, from.Y);
        // Control point: the midpoint moved sideways (to the left of the direction of travel
        // from the smaller to the larger id, which the caller has folded into the sign).
        double cx = (from.X + to.X) / 2 - dy / len * lane * 2, cy = (from.Y + to.Y) / 2 + dx / len * lane * 2;
        var (x1, y1) = LayoutEngine.RectBorderPoint(from.X, from.Y, NodeW, NodeH, cx, cy);
        var (x2, y2) = Pullback(LayoutEngine.RectBorderPoint(to.X, to.Y, NodeW, NodeH, cx, cy), (cx, cy));
        if (lane == 0)
            return ($"M {F(x1)} {F(y1)} L {F(x2)} {F(y2)}", x1 + (x2 - x1) * along, y1 + (y2 - y1) * along - 6);
        // Point of the quadratic curve at t = along.
        double t = along, u = 1 - t;
        double mx = u * u * x1 + 2 * u * t * cx + t * t * x2, my = u * u * y1 + 2 * u * t * cy + t * t * y2;
        return ($"M {F(x1)} {F(y1)} Q {F(cx)} {F(cy)}, {F(x2)} {F(y2)}", mx, my - 6);
    }

    /// <summary>Stops the line short of <paramref name="tip"/> so the arrowhead ends on the border.</summary>
    private static (double X, double Y) Pullback((double x, double y) tip, (double X, double Y) from)
    {
        double dx = from.X - tip.x, dy = from.Y - tip.y, len = Math.Sqrt(dx * dx + dy * dy);
        return len <= ArrowLength ? (tip.x, tip.y) : (tip.x + dx / len * 1.5, tip.y + dy / len * 1.5);
    }

    private static string F(double v) => v.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
}
