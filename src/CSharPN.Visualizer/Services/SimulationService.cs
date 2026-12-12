using System.Text.Json;
using CSharPN.Core;
using CSharPN.Visualizer.Layout;

namespace CSharPN.Visualizer.Services;

/// <summary>
/// Scoped service that owns one CPN simulation session per browser tab.
/// Supports step, run (async loop) and reset.  Thread-safe via a semaphore.
/// </summary>
public sealed partial class SimulationService : IAsyncDisposable
{
    private CpnModel?            _model;
    private CpnSimulator?        _sim;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _lock = new(1, 1);

    // ── Public state ──────────────────────────────────────────────────────────

    public string    ModelName  { get; private set; } = "";
    public int       StepCount  { get; private set; }
    public bool      IsRunning  { get; private set; }
    public bool      IsDeadlock { get; private set; }
    public int       SpeedMs    { get; set; } = 300;

    public CpnModel? Model => _model;

    public CpnTime? GlobalClock => (_model as TimedCpnModel)?.GlobalClock;

    public IReadOnlyList<PageGroup>? PageGroups { get; private set; }

    /// <summary>Page names for hierarchical navigation. Null for flat models.</summary>
    public IReadOnlyList<string>? PageNames { get; private set; }

    /// <summary>Current page being viewed. Null = top page (or flat model).</summary>
    public string? CurrentPage { get; private set; }

    /// <summary>Path to the model source file (for source navigation). Null for catalog models.</summary>
    public string? ModelFilePath { get; set; }

    /// <summary>Element name → line number in the source file.</summary>
    public Dictionary<string, int> SourceMap { get; set; } = [];

    /// <summary>Variable name → lines of its declarations in the source file (<see cref="SourceLocator"/>).</summary>
    public Dictionary<string, List<int>> VariableDeclarations { get; set; } = [];

    public IReadOnlyList<(Transition Transition, BindingSnapshot Binding)> EnabledBindings
        { get; private set; } = [];

    public LayoutResult Layout { get; private set; } = new([], [], 900, 500);

    /// <summary>
    /// Result of the last marking migration; null when no migration was attempted
    /// (e.g. first load or preserveMarking was false).
    /// </summary>
    public MarkingMigrationResult? LastMigration { get; private set; }

    /// <summary>
    /// Last hot-reload compile error, or null when the last reload succeeded.
    /// Set by <c>ModelFileWatcher</c> when compilation fails.
    /// </summary>
    public string? LastHotError { get; private set; }

    /// <summary>Sets (or clears) the hot-reload error and notifies subscribers.</summary>
    public void SetHotError(string? error)
    {
        LastHotError = error;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// When true the UI hides the model-selector dropdown and shows only the
    /// model loaded via hot-reload (single-model mode via serve.sh &lt;model.cs&gt;).
    /// Set by the circuit handler based on <c>ModelFileWatcher.HasInitialModel</c>.
    /// </summary>
    public bool HideModelSelector { get; set; }

    /// <summary>
    /// The models the watched file declares, by class name. With more than one the UI
    /// offers them in a dropdown. Set by <c>ModelFileWatcher</c>.
    /// </summary>
    public IReadOnlyList<string> FileModels { get; set; } = [];

    /// <summary>
    /// The model of <see cref="FileModels"/> this session chose; null until the user
    /// chooses, when the file's default model (the one under the editor's cursor) is shown.
    /// </summary>
    public string? ChosenFileModel { get; set; }

    /// <summary>Switches this session to another model of <see cref="FileModels"/>.</summary>
    public Func<string, Task>? ChooseFileModel { get; set; }

    // ── Notification ──────────────────────────────────────────────────────────

    /// <summary>
    /// Raised on every state change.  Subscribers must marshal to the UI thread
    /// via <c>InvokeAsync(StateHasChanged)</c>.
    /// </summary>
    public event Action? StateChanged;

    // ── Model loading ─────────────────────────────────────────────────────────

    /// <param name="preserveMarking">
    /// When true the current marking is snapshot before the swap and restored
    /// into the new model for every place whose name and token type are unchanged.
    /// </param>
    public async Task LoadModelAsync(CpnModel model, string name,
                                     bool preserveMarking = false)
    {
        await _lock.WaitAsync();
        try
        {
            var oldModel = preserveMarking ? _model : null;

            StopRunLocked();
            _model      = model;
            ModelName   = name;
            _sim        = new CpnSimulator(model);
            var hier = model as HierarchicalCpnModel;
            PageGroups  = hier?.GetPageGroups();
            PageNames   = hier?.GetPageNames();
            CurrentPage = null;
            StepCount   = 0;
            LoadLayout();
            Layout      = ComputeCurrentLayout();

            LastHotError = null;

            if (oldModel != null)
            {
                var (r, s) = model.MigrateMarkingFrom(oldModel);
                LastMigration = new MarkingMigrationResult(r, s);
            }
            else LastMigration = null;

            RefreshEnabled();

            // The state graph belongs to the model that was replaced. A reload of the same
            // model draws it again unfolded as far as it was; another model starts afresh.
            if (Mode == ViewMode.StateSpace)
            {
                if (preserveMarking) ReloadStateSpaceLocked();
                else StartStateSpaceLocked();
            }
        }
        finally { _lock.Release(); }

        StateChanged?.Invoke();
    }

    // ── Stepping ──────────────────────────────────────────────────────────────

    public async Task<bool> StepAsync()
    {
        bool ok;
        await _lock.WaitAsync();
        try   { ok = StepLocked(); }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
        return ok;
    }

    private bool StepLocked()
    {
        if (_sim == null || IsDeadlock) return false;
        var ok = _sim.Step();
        if (ok) StepCount++;
        RefreshEnabled();
        return ok;
    }

    // ── Running ───────────────────────────────────────────────────────────────

    public async Task StartRunAsync()
    {
        if (IsRunning || _sim == null) return;
        _cts      = new CancellationTokenSource();
        IsRunning = true;
        StateChanged?.Invoke();

        try
        {
            while (!_cts.Token.IsCancellationRequested && !IsDeadlock)
            {
                await _lock.WaitAsync(_cts.Token);
                try   { if (!StepLocked()) break; }
                finally { _lock.Release(); }
                StateChanged?.Invoke();
                await Task.Delay(SpeedMs, _cts.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }   // the run was stopped (and its token source disposed) while stepping
        finally
        {
            IsRunning = false;
            StateChanged?.Invoke();
        }
    }

    public void PauseRun() => _cts?.Cancel();

    // ── Reset ─────────────────────────────────────────────────────────────────

    public async Task ResetAsync()
    {
        await _lock.WaitAsync();
        try
        {
            StopRunLocked();
            if (_model != null)
                lock (_model.SyncRoot) _model.Reset();   // marking and, for a timed model, the clock
            StepCount  = 0;
            LastMigration = null;
            RefreshEnabled();
        }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    // ── Fire specific binding ─────────────────────────────────────────────────

    public async Task FireAsync(Transition t, BindingSnapshot b)
    {
        await _lock.WaitAsync();
        try
        {
            if (_sim == null) return;
            try
            {
                _sim.Step(t, b);
                StepCount++;
            }
            catch (InvalidOperationException)
            {
                // The binding went stale: another driver of the model fired since the UI
                // listed it. Refresh below and let the user pick again.
            }
            RefreshEnabled();
        }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    // ── Page navigation ──────────────────────────────────────────────────────

    /// <summary>Switch the current page view. Null = top page.</summary>
    public void SwitchPage(string? pageName)
    {
        CurrentPage = pageName;
        Layout = ComputeCurrentLayout();
        StateChanged?.Invoke();
    }

    private LayoutResult ComputeCurrentLayout()
    {
        if (_model is not HierarchicalCpnModel hier)
            return LayoutEngine.Compute(_model ?? new EmptyModel());

        if (CurrentPage == null)
        {
            // Top page view: shared places + substitution transitions
            var (nodes, edges) = hier.GetTopPageView();
            return LayoutEngine.Compute(nodes, edges);
        }
        else
        {
            // Sub-page view: port places + local places + transitions
            var (nodes, edges) = hier.GetSubPageView(CurrentPage);
            return LayoutEngine.Compute(nodes, edges);
        }
    }

    private sealed class EmptyModel : CpnModel { }

    // ── Layout persistence ────────────────────────────────────────────────────

    /// <summary>
    /// Path to the .layout file (e.g. model2.cs.layout). Set by ModelFileWatcher.
    /// Null for catalog models (no persistence).
    /// </summary>
    public string? LayoutFilePath { get; set; }

    // page key ("" = top) → nodeId → node data
    private Dictionary<string, Dictionary<string, NodeLayout>> _layoutData = [];

    public sealed class NodeLayout
    {
        public double? X { get; set; }
        public double? Y { get; set; }
        public bool? ShowMarking { get; set; }

        /// <summary>
        /// User drag offsets for movable labels attached to this entity, keyed by
        /// label kind (e.g. "inscription", "guard", "type", "init"). For arcs the
        /// owning entity id is the arc's <see cref="LayoutArc.Key"/> ("fromId|toId", with
        /// "|index" appended for the second and later of several parallel arcs).
        /// </summary>
        public Dictionary<string, LabelOffset>? Labels { get; set; }

        /// <summary>
        /// User-placed arc waypoints (bends). Only set for arc entries, whose id is
        /// the arc's <see cref="LayoutArc.Key"/>.
        /// </summary>
        public List<LayoutPoint>? Bends { get; set; }
    }

    public sealed class LabelOffset
    {
        public double Dx { get; set; }
        public double Dy { get; set; }
    }

    public sealed class LayoutPoint
    {
        public double X { get; set; }
        public double Y { get; set; }
    }

    private NodeLayout EnsureNode(string nodeId)
    {
        var pageKey = CurrentPage ?? "";
        if (!_layoutData.TryGetValue(pageKey, out var page))
            _layoutData[pageKey] = page = [];
        if (!page.TryGetValue(nodeId, out var node))
            page[nodeId] = node = new();
        return node;
    }

    /// <summary>Record a node position and persist to file.</summary>
    public void SaveNodePosition(string nodeId, double x, double y)
    {
        var node = EnsureNode(nodeId);
        node.X = Math.Round(x, 1);
        node.Y = Math.Round(y, 1);
        PersistLayout();
    }

    /// <summary>Returns saved position overrides for the current page.</summary>
    public Dictionary<string, (double X, double Y)> GetCurrentPageOverrides()
    {
        var pageKey = CurrentPage ?? "";
        if (!_layoutData.TryGetValue(pageKey, out var page)) return [];
        var result = new Dictionary<string, (double, double)>();
        foreach (var (id, n) in page)
            if (n.X.HasValue && n.Y.HasValue)
                result[id] = (n.X.Value, n.Y.Value);
        return result;
    }

    /// <summary>
    /// Clears all saved node positions for the current page (autolayout reset).
    /// ShowMarking flags are preserved.
    /// </summary>
    public void ResetNodePositions()
    {
        var pageKey = CurrentPage ?? "";
        if (_layoutData.TryGetValue(pageKey, out var page))
            foreach (var node in page.Values) { node.X = null; node.Y = null; node.Bends = null; }
        PersistLayout();
    }

    /// <summary>Toggle expanded marking for a place and persist.</summary>
    public bool ToggleExpandedMarking(string placeId)
    {
        var node = EnsureNode(placeId);
        var show = !(node.ShowMarking ?? false);
        node.ShowMarking = show ? true : null; // omit false from JSON
        PersistLayout();
        return show;
    }

    /// <summary>Returns expanded marking place ids for the current page.</summary>
    public HashSet<string> GetCurrentExpandedMarkings()
    {
        var pageKey = CurrentPage ?? "";
        if (!_layoutData.TryGetValue(pageKey, out var page)) return [];
        return page.Where(kv => kv.Value.ShowMarking == true)
                   .Select(kv => kv.Key).ToHashSet();
    }

    /// <summary>Record a movable-label drag offset and persist it.</summary>
    public void SaveLabelOffset(string entityId, string kind, double dx, double dy)
    {
        var node = EnsureNode(entityId);
        node.Labels ??= [];
        if (Math.Abs(dx) < 0.05 && Math.Abs(dy) < 0.05)
            node.Labels.Remove(kind);                 // back at default → don't persist
        else
            node.Labels[kind] = new LabelOffset { Dx = Math.Round(dx, 1), Dy = Math.Round(dy, 1) };
        if (node.Labels.Count == 0) node.Labels = null;
        PersistLayout();
    }

    /// <summary>Returns label offsets for the current page, keyed by (entityId, kind).</summary>
    public Dictionary<(string Id, string Kind), (double Dx, double Dy)> GetCurrentLabelOffsets()
    {
        var result = new Dictionary<(string, string), (double, double)>();
        var pageKey = CurrentPage ?? "";
        if (!_layoutData.TryGetValue(pageKey, out var page)) return result;
        foreach (var (id, n) in page)
            if (n.Labels != null)
                foreach (var (kind, off) in n.Labels)
                    result[(id, kind)] = (off.Dx, off.Dy);
        return result;
    }

    /// <summary>Record user-placed arc waypoints (bends) and persist them.</summary>
    /// <param name="arcKey">The arc's <see cref="LayoutArc.Key"/>.</param>
    public void SaveArcBends(string arcKey, IReadOnlyList<(double X, double Y)> bends)
    {
        var node = EnsureNode(arcKey);
        node.Bends = bends.Count == 0
            ? null
            : bends.Select(b => new LayoutPoint { X = Math.Round(b.X, 1), Y = Math.Round(b.Y, 1) }).ToList();
        PersistLayout();
    }

    /// <summary>Returns user-placed arc bends for the current page, keyed by <see cref="LayoutArc.Key"/>.</summary>
    public Dictionary<string, List<(double X, double Y)>> GetCurrentArcBends()
    {
        var result = new Dictionary<string, List<(double X, double Y)>>();
        var pageKey = CurrentPage ?? "";
        if (!_layoutData.TryGetValue(pageKey, out var page)) return result;
        foreach (var (id, n) in page)
        {
            if (n.Bends is not { Count: > 0 }) continue;
            result[id] = n.Bends.Select(p => (p.X, p.Y)).ToList();
        }
        return result;
    }

    /// <summary>Load layout data from file (called on model load).</summary>
    internal void LoadLayout()
    {
        _layoutData = [];
        if (LayoutFilePath == null || !File.Exists(LayoutFilePath)) return;
        try
        {
            var json = File.ReadAllText(LayoutFilePath);
            _layoutData = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, NodeLayout>>>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        }
        catch { _layoutData = []; }
    }

    private static readonly JsonSerializerOptions _layoutJsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private void PersistLayout()
    {
        if (LayoutFilePath == null) return;
        try { File.WriteAllText(LayoutFilePath, JsonSerializer.Serialize(_layoutData, _layoutJsonOpts)); }
        catch { /* best effort */ }
    }

    // ── External mutation notification ─────────────────────────────────────────

    /// <summary>
    /// Call when the model has been mutated externally (e.g. by an API host
    /// firing transitions outside the simulator).  Refreshes enabled bindings,
    /// increments the step count and notifies the UI.
    /// </summary>
    public async Task NotifyExternalChangeAsync()
    {
        await _lock.WaitAsync();
        try
        {
            StepCount++;
            RefreshEnabled();
        }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    // ── Internals ─────────────────────────────────────────────────────────────

    private void RefreshEnabled()
    {
        if (_sim == null) { EnabledBindings = []; IsDeadlock = false; return; }
        // For timed models: advance the clock when nothing is currently enabled
        // so the UI shows what is actually fireable on the next step.
        _sim.AdvanceClock();
        EnabledBindings = _sim.GetEnabled();
        // The clock now stands at the earliest time anything is enabled, so an empty list
        // means nothing is enabled now or later: the marking is dead.
        IsDeadlock = EnabledBindings.Count == 0;
    }

    private void StopRunLocked()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync();
        try   { StopRunLocked(); }
        finally { _lock.Release(); }
        _lock.Dispose();
    }
}

/// <summary>Result of migrating a marking across a model hot-reload.</summary>
public sealed record MarkingMigrationResult(int Restored, int Skipped);
