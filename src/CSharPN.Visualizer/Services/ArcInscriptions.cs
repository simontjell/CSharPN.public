using CSharPN.Core;
using CSharPN.Visualizer.Layout;

namespace CSharPN.Visualizer.Services;

/// <summary>Maps the arcs of a model to the arcs of its drawing.</summary>
public static class ArcInscriptions
{
    /// <summary>
    /// The inscription of every arc of <paramref name="transitions"/>, keyed by
    /// <see cref="LayoutArc.Key"/>. Arcs are numbered per (from, to) in the order of
    /// <see cref="Transition.GetArcViews"/> — the order in which <see cref="LayoutEngine"/>
    /// numbers them — so each of several parallel arcs keeps its own inscription.
    /// </summary>
    public static Dictionary<string, string> ByArcKey(IEnumerable<Transition> transitions)
    {
        var result = new Dictionary<string, string>();
        foreach (var t in transitions)
        {
            var parallel = new Dictionary<(string, string), int>();
            foreach (var av in t.GetArcViews())
            {
                var (from, to) = av.Direction == ArcDirection.Input
                    ? (av.Place.Name, t.Name)
                    : (t.Name, av.Place.Name);
                int index = parallel.GetValueOrDefault((from, to));
                parallel[(from, to)] = index + 1;
                result[LayoutArc.MakeKey(from, to, index)] = av.Inscription;
            }
        }
        return result;
    }
}
