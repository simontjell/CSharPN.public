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
