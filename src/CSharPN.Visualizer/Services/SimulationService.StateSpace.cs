using CSharPN.Analysis;
using CSharPN.Core;
using CSharPN.Visualizer.Layout;

namespace CSharPN.Visualizer.Services;

/// <summary>What the visualizer shows: the net being simulated, or its state space.</summary>
public enum ViewMode { Simulator, StateSpace }

// State space view: the state graph of the model, explored on demand from the marking the
// simulation stands in. A marking that has been found but not expanded is drawn faded;
// expanding it adds the markings reachable from it in one step.
public sealed partial class SimulationService
{
    public ViewMode Mode { get; private set; } = ViewMode.Simulator;

    /// <summary>The explored part of the state space; null outside state space mode.</summary>
    public StateSpace? StateSpace { get; private set; }

    /// <summary>The drawing of <see cref="StateSpace"/>.</summary>
    public StateGraphDrawing? StateGraph { get; private set; }

    /// <summary>The node whose marking is shown in the side panel.</summary>
    public StateNode? SelectedState { get; private set; }

    /// <summary>Why the last expansion failed (an inscription threw), or null.</summary>
    public string? StateSpaceError { get; private set; }

    /// <summary>
    /// Switches between simulating and exploring the state space. Entering state space mode
    /// pauses the simulation and starts the graph at the current marking.
    /// </summary>
    public async Task SetModeAsync(ViewMode mode)
    {
        await _lock.WaitAsync();
        try
        {
            StopRunLocked();
            Mode = mode;
            if (mode == ViewMode.StateSpace) StartStateSpaceLocked();
            else ClearStateSpace();
        }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    /// <summary>Starts the state graph afresh from the current marking.</summary>
    public async Task RestartStateSpaceAsync()
    {
        await _lock.WaitAsync();
        try   { if (Mode == ViewMode.StateSpace) StartStateSpaceLocked(); }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    /// <summary>
    /// A click on node <paramref name="id"/>: an unexpanded node is expanded (its successors
    /// appear, faded); either way the node becomes the selected one.
    /// </summary>
    public async Task OpenStateAsync(int id)
    {
        await _lock.WaitAsync();
        try
        {
            if (StateSpace is not { } space || id < 1 || id > space.Nodes.Count) return;
            var node = space[id];
            SelectedState = node;
            if (!node.IsExpanded) ExpandLocked(node);
        }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Puts the model in the marking of node <paramref name="id"/> and returns to the
    /// simulator, which continues from there.
    /// </summary>
    public async Task SimulateFromStateAsync(int id)
    {
        await _lock.WaitAsync();
        try
        {
            if (_model is null || StateSpace is not { } space || id < 1 || id > space.Nodes.Count) return;
            lock (_model.SyncRoot) _model.SetState(space[id].State);
            Mode = ViewMode.Simulator;
            ClearStateSpace();
            StepCount = 0;
            LastMigration = null;
            RefreshEnabled();
        }
        finally { _lock.Release(); }
        StateChanged?.Invoke();
    }

    private void StartStateSpaceLocked()
    {
        ClearStateSpace();
        if (_model is null) return;
        StateSpace    = Analysis.StateSpace.Start(_model);
        SelectedState = StateSpace.Initial;
        ExpandLocked(StateSpace.Initial);
    }

    /// <summary>
    /// Starts the state graph afresh for a model that replaced the one the graph was drawn
    /// for, and unfolds it as far as it was: a marking that was expanded is expanded again
    /// when the new model still reaches it through markings that are themselves expanded.
    /// A marking the edit changed is a new marking, and is drawn faded. The selection is
    /// kept when its marking is still in the graph.
    /// </summary>
    private void ReloadStateSpaceLocked()
    {
        var expanded = StateSpace?.Nodes.Where(n => n.IsExpanded).Select(Fingerprint).ToHashSet();
        var selected = SelectedState is { } s ? Fingerprint(s) : null;

        StartStateSpaceLocked();
        if (StateSpace is not { } space || expanded is null) return;

        try
        {
            // Nodes grows as markings are expanded, so this also reaches what they lead to.
            for (int i = 0; i < space.Nodes.Count; i++)
                if (!space.Nodes[i].IsExpanded && expanded.Contains(Fingerprint(space.Nodes[i])))
                    space.Expand(space.Nodes[i]);
        }
        catch (StateSpaceException ex)
        {
            StateSpaceError = ex.Message;
        }

        if (selected != null)
            SelectedState = space.Nodes.FirstOrDefault(n => Fingerprint(n) == selected) ?? space.Initial;
        StateGraph = StateGraphLayout.Compute(space);
    }

    // What a marking looks like: its clock and the tokens on each place, as text. The tokens
    // of a rebuilt model are values of freshly loaded types, never equal to the old ones, so
    // markings are compared across a reload by how they are written.
    private static string Fingerprint(StateNode node)
        => node.Clock + "\n" + string.Join("\n", node.Space.Places.Select(
               p => p.Name + "\t" + string.Join("\t", node.MarkingTerms(p))));

    private void ExpandLocked(StateNode node)
    {
        try
        {
            StateSpace!.Expand(node);
            StateSpaceError = null;
        }
        catch (StateSpaceException ex)
        {
            StateSpaceError = ex.Message;
        }
        StateGraph = StateGraphLayout.Compute(StateSpace!);
    }

    private void ClearStateSpace()
    {
        StateSpace      = null;
        StateGraph      = null;
        SelectedState   = null;
        StateSpaceError = null;
    }
}
