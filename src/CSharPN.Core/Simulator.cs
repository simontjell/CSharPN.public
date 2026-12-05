namespace CSharPN.Core;

// ── Event args ────────────────────────────────────────────────────────────────

public sealed class TransitionFiredEventArgs(
    Transition transition,
    BindingSnapshot binding,
    int stepNumber) : EventArgs
{
    public Transition Transition { get; } = transition;
    public BindingSnapshot Binding { get; } = binding;

    /// <summary>Number of this occurrence, counted from the creation of the simulator.</summary>
    public int StepNumber { get; } = stepNumber;
}

// ── Options and result ────────────────────────────────────────────────────────

public sealed record SimulationOptions
{
    /// <summary>Maximum number of transition firings before stopping.</summary>
    public int MaxSteps { get; init; } = 10_000;

    /// <summary>Source of randomness for this run. Null = the simulator's own.</summary>
    public Random? Random { get; init; }

    /// <summary>Optional logger called with a description string at each step.</summary>
    public Action<string>? Logger { get; init; }
}

/// <summary>Result of a <see cref="CpnSimulator.Run(SimulationOptions?)"/>.</summary>
/// <param name="Steps">Number of binding elements that occurred during this run.</param>
/// <param name="IsDeadlock">True when the run ended in a dead marking.</param>
/// <param name="TerminationReason">Why the run ended, for display.</param>
public sealed record SimulationResult(int Steps, bool IsDeadlock, string TerminationReason);

// ── Simulator ─────────────────────────────────────────────────────────────────

/// <summary>
/// Executes a <see cref="CpnModel"/>: repeatedly picks one enabled binding element, uniformly
/// at random among all enabled binding elements of all transitions, and lets it occur.
/// </summary>
/// <remarks>
/// For a <see cref="TimedCpnModel"/> the simulator also maintains the global clock (Jensen
/// &amp; Kristensen 2009, Chapter 10): when no binding element is enabled at the current model
/// time, the clock advances to the earliest time at which one is. A marking is dead only when
/// nothing is enabled now or at any later time.
/// </remarks>
public sealed class CpnSimulator
{
    private readonly Random _random;
    private int _stepCount;

    public CpnModel Model { get; }

    /// <summary>Raised after each transition firing.</summary>
    public event EventHandler<TransitionFiredEventArgs>? TransitionFired;

    /// <summary>Raised when a dead marking is reached.</summary>
    public event EventHandler? DeadlockReached;

    /// <param name="model">The model to execute.</param>
    /// <param name="random">Source of randomness; pass a seeded instance for reproducible runs.</param>
    public CpnSimulator(CpnModel model, Random? random = null)
    {
        Model   = model;
        _random = random ?? new Random();
    }

    // ── Inspection ────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns all binding elements enabled in the current marking (and, for a timed model,
    /// at the current model time).
    /// </summary>
    public IReadOnlyList<(Transition Transition, BindingSnapshot Binding)> GetEnabled()
    {
        lock (Model.SyncRoot) return GetEnabledLocked();
    }

    private List<(Transition, BindingSnapshot)> GetEnabledLocked()
    {
        var result = new List<(Transition, BindingSnapshot)>();
        foreach (var t in Model.Transitions)
            foreach (var b in t.GetEnabledBindings())
                result.Add((t, b));
        return result;
    }

    // ── Model time ────────────────────────────────────────────────────────────

    /// <summary>
    /// Timed models: if no binding element is enabled at the current model time, advances the
    /// global clock to the earliest time at which one is. Returns true if the clock moved.
    /// Does nothing for an untimed model, or when nothing will ever be enabled.
    /// </summary>
    public bool AdvanceClock()
    {
        lock (Model.SyncRoot)
        {
            var before = Model.Clock;
            EnabledAfterAdvancing(limit: null);
            return Model.Clock != before;
        }
    }

    /// <summary>
    /// The binding elements enabled at the earliest model time ≥ now at which any is enabled,
    /// with the clock advanced to that time. Empty when the marking is dead, or when the next
    /// enabling lies beyond <paramref name="limit"/> — the clock is never moved past the limit,
    /// and it is left unchanged when nothing becomes enabled.
    /// </summary>
    private List<(Transition, BindingSnapshot)> EnabledAfterAdvancing(CpnTime? limit)
    {
        var enabled = GetEnabledLocked();
        if (enabled.Count > 0 || Model is not TimedCpnModel timed) return enabled;

        var start = timed.GlobalClock;
        while (enabled.Count == 0)
        {
            var next = timed.GetNextReadyTime(timed.GlobalClock);
            if (next is null || next > limit)
            {
                timed.SetClock(start);
                break;
            }
            timed.SetClock(next.Value);
            enabled = GetEnabledLocked();
        }
        return enabled;
    }

    // ── Single step ───────────────────────────────────────────────────────────

    /// <summary>
    /// Lets a uniformly random enabled binding element occur, advancing the clock of a timed
    /// model first when nothing is enabled at the current time.
    /// Returns <c>false</c> if the marking is dead.
    /// </summary>
    public bool Step() => Step(_random, limit: null, logger: null) == StepOutcome.Fired;

    internal enum StepOutcome { Fired, Dead, BeyondLimit }

    internal StepOutcome Step(Random random, CpnTime? limit, Action<string>? logger)
    {
        // "Pick an enabled binding element" and "let it occur" must be one atomic unit:
        // another thread firing in between would invalidate the binding we picked.
        TransitionFiredEventArgs args;
        lock (Model.SyncRoot)
        {
            var before  = Model.Clock;
            var enabled = EnabledAfterAdvancing(limit);
            if (enabled.Count == 0)
            {
                bool dead = Model is not TimedCpnModel timed || timed.GetNextReadyTime(timed.GlobalClock) is null;
                if (!dead) return StepOutcome.BeyondLimit;
                logger?.Invoke("Dead marking – no enabled binding elements.");
                DeadlockReached?.Invoke(this, EventArgs.Empty);
                return StepOutcome.Dead;
            }

            if (Model.Clock != before) logger?.Invoke($"  [Clock: {before} → {Model.Clock}]");
            var (t, b) = enabled[random.Next(enabled.Count)];
            logger?.Invoke(Model is TimedCpnModel
                ? $"  t={Model.Clock.Value,5} step {_stepCount + 1,4}: {t.Name} [{b}]"
                : $"Step {_stepCount + 1,4}: {t.Name} [{b}]");
            args = FireLocked(t, b);
        }
        TransitionFired?.Invoke(this, args);
        return StepOutcome.Fired;
    }

    /// <summary>
    /// Lets a specific binding element occur. Use this for deterministic step-by-step control,
    /// e.g. in tests or interactive simulators.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding element is not enabled.</exception>
    public void Step(Transition transition, BindingSnapshot binding)
    {
        TransitionFiredEventArgs args;
        lock (Model.SyncRoot) args = FireLocked(transition, binding);
        TransitionFired?.Invoke(this, args);
    }

    // ── Full run ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs the simulation until a dead marking or <see cref="SimulationOptions.MaxSteps"/> is reached.
    /// </summary>
    public SimulationResult Run(SimulationOptions? options = null)
    {
        options ??= new SimulationOptions();
        var (steps, outcome) = Run(options.MaxSteps, options.Random, limit: null, options.Logger);
        return outcome == StepOutcome.Dead
            ? new SimulationResult(steps, IsDeadlock: true, "Deadlock – no enabled transitions.")
            : new SimulationResult(steps, IsDeadlock: false, $"Maximum steps ({options.MaxSteps}) reached.");
    }

    /// <summary>
    /// Steps until <paramref name="maxSteps"/> binding elements have occurred (outcome
    /// <see cref="StepOutcome.Fired"/>) or a step could not be taken. The lock is taken per
    /// step, not around the whole run, so a concurrent driver of the model is not starved.
    /// </summary>
    internal (int Steps, StepOutcome Outcome) Run(int maxSteps, Random? random, CpnTime? limit, Action<string>? logger)
    {
        random ??= _random;
        for (int steps = 0; steps < maxSteps; steps++)
        {
            var outcome = Step(random, limit, logger);
            if (outcome != StepOutcome.Fired) return (steps, outcome);
        }
        return (maxSteps, StepOutcome.Fired);
    }

    /// <summary>Fires and bumps the step counter. Caller must hold <see cref="CpnModel.SyncRoot"/>.</summary>
    private TransitionFiredEventArgs FireLocked(Transition t, BindingSnapshot b)
    {
        t.Fire(b);
        _stepCount++;
        return new TransitionFiredEventArgs(t, b, _stepCount);
    }
}
