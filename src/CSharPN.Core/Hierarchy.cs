namespace CSharPN.Core;

// ── PageGroup ─────────────────────────────────────────────────────────────────

/// <summary>
/// Describes which places and transitions belong to a single sub-page,
/// used by the visualizer to draw page-group boundaries.
/// </summary>
public sealed record PageGroup(
    string PageName,
    IReadOnlyList<string> PlaceIds,
    IReadOnlyList<string> TransitionIds,
    IReadOnlyList<PortInfo> Ports);

/// <summary>Port place with direction, for visualization.</summary>
public sealed record PortInfo(string PlaceName, PortType Direction);

// ── PortType ──────────────────────────────────────────────────────────────────

/// <summary>
/// Direction of a port place in a hierarchical CPN (Jensen &amp; Kristensen 2009, Chapter 5;
/// the port types of CPN Tools). It restricts the arcs the sub-page may connect to the port:
/// the page only takes tokens from an <see cref="In"/> port and only adds tokens to an
/// <see cref="Out"/> port (<see cref="HierarchicalCpnModel.AddSubPage"/> checks this).
/// </summary>
public enum PortType
{
    /// <summary>Tokens flow into the sub-page (from the parent socket).</summary>
    In,
    /// <summary>Tokens flow out of the sub-page (to the parent socket).</summary>
    Out,
    /// <summary>Tokens flow in both directions.</summary>
    InOut
}

// ── CpnPage ───────────────────────────────────────────────────────────────────

/// <summary>
/// A named page in a hierarchical CPN.  Derive from this class to define a
/// sub-page with typed port places declared via <see cref="In{T}"/>,
/// <see cref="Out{T}"/> and <see cref="InOut{T}"/> (CPN Tools style).
/// </summary>
public abstract class CpnPage : CpnModel
{
    private readonly Dictionary<IPlace, PortType> _portPlaces = new(ReferenceEqualityComparer.Instance);

    private TimedCpnModel? _parent;

    protected CpnPage(string name) : base(name) { }

    /// <summary>Called by <see cref="HierarchicalCpnModel.AddSubPage"/>: the page shares its parent's global clock.</summary>
    internal void AttachTo(TimedCpnModel parent) => _parent = parent;

    internal override CpnTime Clock => _parent?.Clock ?? CpnTime.Zero;

    // ── Port declarations (CPN Tools style) ──────────────────────────────────

    /// <summary>Declares an <b>input</b> port — tokens flow into the sub-page.</summary>
    protected Place<T> In<T>(Place<T> socket) where T : notnull
    { _portPlaces[socket] = PortType.In; return socket; }

    /// <summary>Declares an <b>output</b> port — tokens flow out of the sub-page.</summary>
    protected Place<T> Out<T>(Place<T> socket) where T : notnull
    { _portPlaces[socket] = PortType.Out; return socket; }

    /// <summary>Declares a <b>bidirectional</b> port — tokens flow in both directions.</summary>
    protected Place<T> InOut<T>(Place<T> socket) where T : notnull
    { _portPlaces[socket] = PortType.InOut; return socket; }

    /// <summary>Returns <see langword="true"/> if <paramref name="place"/> is a declared port.</summary>
    internal bool IsPort(IPlace place) => _portPlaces.ContainsKey(place);

    /// <summary>Returns all port places with their directions.</summary>
    internal IReadOnlyList<PortInfo> GetPortInfos() =>
        _portPlaces.Select(kv => new PortInfo(kv.Key.Name, kv.Value)).ToList();

    /// <summary>The port places of this page.</summary>
    internal IEnumerable<IPlace> PortPlaces => _portPlaces.Keys;

    /// <summary>
    /// Throws when a transition of the page uses a port against its direction: adds tokens to
    /// an <see cref="PortType.In"/> port or removes tokens from an <see cref="PortType.Out"/> port.
    /// </summary>
    internal void CheckPortDirections()
    {
        foreach (var t in Transitions)
            foreach (var arc in t.GetArcViews())
            {
                if (!_portPlaces.TryGetValue(arc.Place, out var port)) continue;
                if (port == PortType.In && arc.Direction == ArcDirection.Output)
                    throw new InvalidOperationException(
                        $"Transition \"{t.Name}\" on page '{Name}' adds tokens to \"{arc.Place.Name}\", " +
                        "which is an In port: the page may only take tokens from it. Declare the port with Out or InOut.");
                if (port == PortType.Out && arc.Direction == ArcDirection.Input)
                    throw new InvalidOperationException(
                        $"Transition \"{t.Name}\" on page '{Name}' takes tokens from \"{arc.Place.Name}\", " +
                        "which is an Out port: the page may only add tokens to it. Declare the port with In or InOut.");
            }
    }

    // ── Building ──────────────────────────────────────────────────────────────

    /// <summary>Creates and registers a local timed place.</summary>
    protected Place<Timed<T>> AddTimedPlace<T>(string name, Multiset<Timed<T>>? initial = null)
        where T : notnull
        => AddPlace(name, initial);
}

// ── HierarchicalCpnModel ──────────────────────────────────────────────────────

/// <summary>
/// A CPN model composed of multiple pages connected by substitution transitions
/// and port places (Jensen Vol. 2 Chapter 2).  Inherits from <see cref="TimedCpnModel"/>
/// so that sub-pages can use timed arcs with the shared global clock.
/// </summary>
public class HierarchicalCpnModel : TimedCpnModel
{
    private readonly record struct SubEntry(CpnPage Page, string SubstitutionName);
    private readonly List<SubEntry> _subPages = [];

    public HierarchicalCpnModel(string name) : base(name) { }

    // ── Public building interface (top-level shared places / transitions) ─────

    /// <summary>Creates a shared (top-level) place that sub-pages may use as port places.</summary>
    public new Place<T> AddPlace<T>(string name, Multiset<T>? initial = null) where T : notnull
        => base.AddPlace(name, initial);

    /// <summary>Starts building a top-level transition.</summary>
    public new TransitionBuilder AddTransition(string name) => base.AddTransition(name);

    // ── Sub-page registration ─────────────────────────────────────────────────

    /// <summary>
    /// Merges <paramref name="page"/> into this model, linking it to a named substitution
    /// transition. The page's local places and its transitions become places and transitions
    /// of this model; its port places are this model's socket places themselves.
    /// </summary>
    public void AddSubPage(CpnPage page, string substitutionTransitionName)
    {
        if (_subPages.Any(e => ReferenceEquals(e.Page, page)))
            throw new InvalidOperationException(
                $"Page '{page.Name}' is already part of model '{Name}'. Create one page object per instance.");

        foreach (var port in page.PortPlaces)
            if (!Places.Contains(port))
                throw new InvalidOperationException(
                    $"Port place \"{port.Name}\" of page '{page.Name}' is not a place of model '{Name}'. " +
                    "A port is assigned to a socket by passing the parent's place to the page.");

        page.CheckPortDirections();

        _subPages.Add(new(page, substitutionTransitionName));
        page.AttachTo(this);

        foreach (var place in page.Places)
            InjectPlace(place);

        foreach (var t in page.Transitions)
            RegisterTransition(t);
    }

    /// <summary>
    /// Describes the substitution links for display / documentation.
    /// </summary>
    public IReadOnlyList<(string SubstitutionName, string PageName)> SubPageLinks =>
        _subPages.Select(e => (e.SubstitutionName, e.Page.Name)).ToList();

    /// <summary>
    /// Returns one <see cref="PageGroup"/> per sub-page listing the local
    /// (non-port) place names, all transition names, and port info.
    /// </summary>
    public IReadOnlyList<PageGroup> GetPageGroups() =>
        _subPages.Select(e => new PageGroup(
            e.Page.Name,
            e.Page.Places.Where(p => !e.Page.IsPort(p)).Select(p => p.Name).ToList(),
            e.Page.Transitions.Select(t => t.Name).ToList(),
            e.Page.GetPortInfos()
        )).ToList();

    // ── Page-level views (for hierarchical navigation) ────────────────────────

    /// <summary>Returns the page tree: top page name + sub-page names.</summary>
    public IReadOnlyList<string> GetPageNames()
    {
        var names = new List<string> { Name };
        names.AddRange(_subPages.Select(s => s.Page.Name));
        return names;
    }

    /// <summary>
    /// Returns nodes and edges for the top-level page view.
    /// Shared places are shown as places; each sub-page as a substitution transition.
    /// Edges connect port places to their substitution transition based on direction.
    /// </summary>
    public (IReadOnlyList<(string Name, bool IsPlace)> Nodes,
            IReadOnlyList<(string From, string To)> Edges) GetTopPageView()
    {
        // Places that are NOT local to any sub-page = shared/top-level
        var localPlaces = _subPages
            .SelectMany(s => s.Page.Places.Where(p => !s.Page.IsPort(p)))
            .ToHashSet(ReferenceEqualityComparer.Instance);

        var nodes = new List<(string Name, bool IsPlace)>();
        foreach (var p in Places)
            if (!localPlaces.Contains(p))
                nodes.Add((p.Name, true));

        // One substitution-transition node per sub-page
        foreach (var sub in _subPages)
            nodes.Add((sub.SubstitutionName, false));

        // Edges: port places ↔ substitution transitions based on direction
        var edges = new List<(string From, string To)>();
        foreach (var sub in _subPages)
        {
            foreach (var port in sub.Page.GetPortInfos())
            {
                switch (port.Direction)
                {
                    case PortType.In:
                        edges.Add((port.PlaceName, sub.SubstitutionName));
                        break;
                    case PortType.Out:
                        edges.Add((sub.SubstitutionName, port.PlaceName));
                        break;
                    case PortType.InOut:
                        edges.Add((port.PlaceName, sub.SubstitutionName));
                        edges.Add((sub.SubstitutionName, port.PlaceName));
                        break;
                }
            }
        }

        return (nodes, edges);
    }

    /// <summary>
    /// Returns nodes and edges for a sub-page view.
    /// Port places + local places + transitions, with arcs from the page's transitions.
    /// </summary>
    public (IReadOnlyList<(string Name, bool IsPlace)> Nodes,
            IReadOnlyList<(string From, string To)> Edges) GetSubPageView(string pageName)
    {
        var sub = _subPages.FirstOrDefault(s => s.Page.Name == pageName);
        if (sub.Page == null)
            return ([], []);

        var page = sub.Page;
        var nodes = new List<(string Name, bool IsPlace)>();

        // Port places
        foreach (var port in page.GetPortInfos())
            nodes.Add((port.PlaceName, true));

        // Local places
        foreach (var p in page.Places)
            if (!page.IsPort(p))
                nodes.Add((p.Name, true));

        // Transitions
        foreach (var t in page.Transitions)
            nodes.Add((t.Name, false));

        // Edges from arc views
        var edges = new List<(string From, string To)>();
        foreach (var t in page.Transitions)
            foreach (var av in t.GetArcViews())
            {
                var e = av.Direction == ArcDirection.Input
                    ? (av.Place.Name, t.Name)
                    : (t.Name, av.Place.Name);
                edges.Add(e);   // parallel arcs are kept: each is drawn
            }

        return (nodes, edges);
    }
}
