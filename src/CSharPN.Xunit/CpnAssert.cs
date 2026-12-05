using CSharPN.Analysis;
using CSharPN.Core;
using Xunit.Sdk;

namespace CSharPN.Xunit;

/// <summary>
/// Thrown by <see cref="CpnAssert"/> when a property of a state space does not hold. The
/// message is the verdict, an explanation and — when there is one — the counterexample,
/// so the xUnit test output reads like a CPN Tools query result.
/// </summary>
public sealed class CpnAssertException : XunitException
{
    public CpnAssertException(PropertyResult result)
        : base(Environment.NewLine + result)
        => Result = result;

    /// <summary>The failed check, including its counterexample.</summary>
    public PropertyResult Result { get; }
}

/// <summary>
/// xUnit assertions over the state space of a CPN model. Each assertion checks one
/// behavioural property and fails with a <see cref="CpnAssertException"/> carrying a
/// shortest counterexample.
/// </summary>
/// <remarks>
/// <para>
/// A property is <em>inconclusive</em> on a partial state space when the explored part
/// neither proves nor refutes it. By default an inconclusive result fails the test, so a
/// green test means the property was verified. Pass <c>allowPartial: true</c> to accept it —
/// the test then documents that no violation was found in the explored part (bounded
/// bug hunting), which is weaker than verification.
/// </para>
/// </remarks>
public static class CpnAssert
{
    // ── Generic ───────────────────────────────────────────────────────────────

    /// <summary>Passes when <paramref name="result"/> holds.</summary>
    public static void Holds(PropertyResult result, bool allowPartial = false)
    {
        if (result.Verdict == Verdict.Holds) return;
        if (result.Verdict == Verdict.Inconclusive && allowPartial) return;
        throw new CpnAssertException(result);
    }

    /// <summary>
    /// Passes when <paramref name="result"/> is violated, and returns the counterexample.
    /// Use it to pin down a known defect — e.g. of a deliberately naive model — so that the
    /// test fails once the defect disappears or changes shape.
    /// </summary>
    public static Trace Violated(PropertyResult result)
    {
        if (result.Verdict != Verdict.Violated)
            throw new XunitException(
                $"Expected the property to be violated, but the verdict was {result.Verdict}.{Environment.NewLine}{result}");
        return result.Trace ?? throw new XunitException(
            $"The property is violated, but no counterexample was produced.{Environment.NewLine}{result}");
    }

    /// <summary>Passes when the state space contains every reachable marking.</summary>
    public static void Complete(StateSpace space)
    {
        if (space.IsComplete) return;
        throw new XunitException(
            $"The state space of {space.Model.Name} is partial: {space.Status} after {space.Nodes.Count} nodes. " +
            "Bound the scenario (fewer tokens, a budget place) or raise StateSpaceOptions.MaxStates.");
    }

    // ── Safety ────────────────────────────────────────────────────────────────

    /// <summary>The predicate holds in every reachable marking.</summary>
    public static void Always(StateSpace space, Func<StateNode, bool> invariant, string? name = null, bool allowPartial = false)
        => Holds(space.Always(invariant, name), allowPartial);

    /// <summary>No reachable marking satisfies the predicate.</summary>
    public static void Never(StateSpace space, Func<StateNode, bool> bad, string? name = null, bool allowPartial = false)
        => Holds(space.Never(bad, name), allowPartial);

    /// <summary>Every occurring binding element satisfies the predicate.</summary>
    public static void AlwaysOnArcs(StateSpace space, Func<StateArc, bool> predicate, string? name = null, bool allowPartial = false)
        => Holds(space.AlwaysOnArcs(predicate, name), allowPartial);

    /// <summary>No binding element satisfying the predicate can occur.</summary>
    public static void NeverOccurs(StateSpace space, Func<StateArc, bool> predicate, string? name = null, bool allowPartial = false)
        => Holds(space.NeverOccurs(predicate, name), allowPartial);

    /// <summary>
    /// The model can only stop in intended final markings (or, with no predicate, never stops).
    /// </summary>
    public static void NoDeadlocks(StateSpace space, Func<StateNode, bool>? isFinal = null, string? name = null, bool allowPartial = false)
        => Holds(space.NoDeadlocks(isFinal, name), allowPartial);

    /// <summary>No place ever holds more than <paramref name="bound"/> tokens.</summary>
    public static void Bounded(StateSpace space, IPlace place, int bound, bool allowPartial = false)
        => Holds(space.Always(n => n.TokenCount(place) <= bound, $"{place.Name} holds at most {bound} token{(bound == 1 ? "" : "s")}"),
                 allowPartial);

    // ── Reachability and liveness ─────────────────────────────────────────────

    /// <summary>Some reachable marking satisfies the predicate.</summary>
    public static Trace Reachable(StateSpace space, Func<StateNode, bool> goal, string? name = null)
    {
        var r = space.Reachable(goal, name);
        Holds(r);
        return r.Trace!;
    }

    /// <summary>The transition is not dead: some binding element of it can occur.</summary>
    public static void CanOccur(StateSpace space, string transitionName, Func<StateArc, bool>? where = null)
        => Holds(space.CanOccur(transitionName, where));

    /// <summary>The transition is live: it can always occur again.</summary>
    public static void Live(StateSpace space, string transitionName)
        => Holds(space.Live(transitionName));

    /// <summary>Every maximal occurrence sequence eventually reaches a marking satisfying the predicate.</summary>
    public static void Eventually(StateSpace space, Func<StateNode, bool> goal, string? name = null)
        => Holds(space.Eventually(goal, name));

    /// <summary>Whenever <paramref name="trigger"/> holds, <paramref name="response"/> inevitably follows.</summary>
    public static void LeadsTo(StateSpace space, Func<StateNode, bool> trigger, Func<StateNode, bool> response, string? name = null)
        => Holds(space.LeadsTo(trigger, response, name));

    /// <summary>From every reachable marking, a marking satisfying the predicate can be reached.</summary>
    public static void AlwaysReachable(StateSpace space, Func<StateNode, bool> home, string? name = null)
        => Holds(space.AlwaysReachable(home, name));

    /// <summary>The CTL formula holds in the initial marking.</summary>
    public static void Satisfies(StateSpace space, Ctl formula, string? name = null)
        => Holds(space.Check(formula, name));
}
