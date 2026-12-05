namespace CSharPN.Core;

// ── Options and result ────────────────────────────────────────────────────────

/// <summary>Options for a <see cref="TimedCpnSimulator"/> run.</summary>
public sealed record TimedSimulationOptions
{
    /// <summary>Maximum number of transition firings (default 10 000).</summary>
    public int MaxSteps { get; init; } = 10_000;

    /// <summary>No binding element occurs at or after this model time (null = unlimited).</summary>
    public CpnTime? MaxTime { get; init; }

    /// <summary>Source of randomness. Null = the simulator's own.</summary>
    public Random? Random { get; init; }

    /// <summary>Optional logger called at each step and on every clock advancement.</summary>
    public Action<string>? Logger { get; init; }
}

/// <summary>Result of a <see cref="TimedCpnSimulator"/> run.</summary>
public sealed record TimedSimulationResult(
    int Steps,
    bool IsDeadlock,
    CpnTime FinalTime,
    string TerminationReason);

// ── TimedCpnSimulator ─────────────────────────────────────────────────────────

/// <summary>
/// <see cref="CpnSimulator"/> for a <see cref="TimedCpnModel"/>, with what only makes sense
/// when there is a clock: a time limit for a run, the final model time in the result, and
/// resetting the clock. The execution itself — including advancing the clock — is
/// <see cref="CpnSimulator"/>'s.
/// </summary>
public sealed class TimedCpnSimulator
{
    private readonly TimedCpnModel _model;
    private readonly CpnSimulator  _inner;

    /// <param name="model">The model to execute.</param>
    /// <param name="random">Source of randomness; pass a seeded instance for reproducible runs.</param>
    public TimedCpnSimulator(TimedCpnModel model, Random? random = null)
    {
        _model = model;
        _inner = new CpnSimulator(model, random);
    }

    /// <summary>The current global simulation clock.</summary>
    public CpnTime GlobalClock => _model.GlobalClock;

    /// <summary>Raised after each transition firing.</summary>
    public event EventHandler<TransitionFiredEventArgs>? TransitionFired
    {
        add    => _inner.TransitionFired += value;
        remove => _inner.TransitionFired -= value;
    }

    /// <summary>Raised when a dead marking is reached.</summary>
    public event EventHandler? DeadlockReached
    {
        add    => _inner.DeadlockReached += value;
        remove => _inner.DeadlockReached -= value;
    }

    /// <inheritdoc cref="CpnSimulator.GetEnabled"/>
    public IReadOnlyList<(Transition Transition, BindingSnapshot Binding)> GetEnabled()
        => _inner.GetEnabled();

    /// <inheritdoc cref="CpnSimulator.AdvanceClock"/>
    public bool AdvanceClock() => _inner.AdvanceClock();

    /// <inheritdoc cref="CpnSimulator.Step()"/>
    public bool Step() => _inner.Step();

    /// <summary>
    /// Lets the given binding element occur at the current model time.
    /// Call <see cref="AdvanceClock"/> first if it only becomes enabled later.
    /// </summary>
    public void Step(Transition t, BindingSnapshot b) => _inner.Step(t, b);

    /// <summary>Resets the global clock to time zero (<see cref="CpnModel.Reset"/> does so too).</summary>
    public void ResetClock()
    {
        lock (_model.SyncRoot) _model.SetClock(CpnTime.Zero);
    }

    /// <summary>
    /// Runs the simulation until <see cref="TimedSimulationOptions.MaxSteps"/>,
    /// <see cref="TimedSimulationOptions.MaxTime"/>, or a dead marking. With a time limit, no
    /// binding element occurs at or after <c>MaxTime</c>, and the clock is not advanced to a
    /// time at which nothing was allowed to occur: <c>FinalTime</c> is the time of the last
    /// occurrence.
    /// </summary>
    public TimedSimulationResult Run(TimedSimulationOptions? options = null)
    {
        options ??= new TimedSimulationOptions();

        // "At or after MaxTime" is "later than MaxTime − 1" in integer time.
        CpnTime? limit = options.MaxTime is { } max ? max + (-1) : null;
        if (limit is not null && _model.GlobalClock > limit.Value)
            return Result(0, CpnSimulator.StepOutcome.BeyondLimit);

        var (steps, outcome) = _inner.Run(options.MaxSteps, options.Random, limit, options.Logger);
        return Result(steps, outcome);

        TimedSimulationResult Result(int steps, CpnSimulator.StepOutcome outcome) => outcome switch
        {
            CpnSimulator.StepOutcome.Dead
                => new(steps, true, _model.GlobalClock, "Deadlock – no future tokens."),
            CpnSimulator.StepOutcome.BeyondLimit
                => new(steps, false, _model.GlobalClock, $"MaxTime ({options.MaxTime}) reached."),
            _   => new(steps, false, _model.GlobalClock, $"MaxSteps ({options.MaxSteps}) reached."),
        };
    }
}
