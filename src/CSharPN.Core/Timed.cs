namespace CSharPN.Core;

// ── CpnTime ───────────────────────────────────────────────────────────────────

/// <summary>
/// Integer-based model-time point for timed CPN (Jensen &amp; Kristensen 2009, Chapter 10).
/// Arithmetic is in whole time units; the global clock never goes backwards.
/// </summary>
public readonly struct CpnTime : IComparable<CpnTime>, IEquatable<CpnTime>
{
    /// <summary>Time zero – the start of a fresh simulation.</summary>
    public static readonly CpnTime Zero = new(0);

    public int Value { get; }

    public CpnTime(int value) => Value = value;

    /// <summary>Returns a new time point <paramref name="delay"/> units in the future.</summary>
    public CpnTime Advance(int delay) => new(Value + delay);

    public static CpnTime operator +(CpnTime t, int delay) => new(t.Value + delay);
    public static int      operator -(CpnTime a, CpnTime b) => a.Value - b.Value;
    public static bool     operator ==(CpnTime a, CpnTime b) => a.Value == b.Value;
    public static bool     operator !=(CpnTime a, CpnTime b) => a.Value != b.Value;
    public static bool     operator  <(CpnTime a, CpnTime b) => a.Value  < b.Value;
    public static bool     operator  >(CpnTime a, CpnTime b) => a.Value  > b.Value;
    public static bool     operator <=(CpnTime a, CpnTime b) => a.Value <= b.Value;
    public static bool     operator >=(CpnTime a, CpnTime b) => a.Value >= b.Value;

    public int  CompareTo(CpnTime other) => Value.CompareTo(other.Value);
    public bool Equals(CpnTime other)    => Value == other.Value;
    public override bool Equals(object? obj) => obj is CpnTime t && Equals(t);
    public override int  GetHashCode()       => Value.GetHashCode();
    public override string ToString()        => $"@{Value}";
}

/// <summary>
/// Implemented by <see cref="Timed{T}"/> so that a place can tell, without knowing
/// <c>T</c>, that its tokens carry time stamps.
/// </summary>
internal interface ITimedToken
{
    CpnTime ReadyAt { get; }

    /// <summary>The colour of the token, without its time stamp (boxed).</summary>
    object Colour { get; }

    /// <summary>The same token with time stamp <paramref name="readyAt"/> (boxed).</summary>
    object WithReadyAt(CpnTime readyAt);
}

// ── Timed<T> ──────────────────────────────────────────────────────────────────

/// <summary>
/// A CPN token of colour <typeparamref name="T"/> annotated with a time stamp
/// <see cref="ReadyAt"/> (Jensen's <c>c@t</c> notation). The token is <em>ready</em>,
/// i.e. can be consumed, once the global clock has reached or passed that time stamp.
/// </summary>
public readonly record struct Timed<T>(T Value, CpnTime ReadyAt) : ITimedToken, IComparable<Timed<T>>
    where T : notnull
{
    /// <summary>
    /// Display order of a timed multiset: by colour, then by time stamp. A colour set without
    /// a natural order is ordered by its text.
    /// </summary>
    public int CompareTo(Timed<T> other)
    {
        int byColour = ColourOrder.Compare(Value, other.Value);
        return byColour != 0 ? byColour : ReadyAt.CompareTo(other.ReadyAt);
    }

    /// <summary>Creates a token that becomes available at absolute time <paramref name="time"/>.</summary>
    public static Timed<T> At(T value, int time) => new(value, new CpnTime(time));

    /// <summary>Creates a token available immediately at the current clock.</summary>
    public static Timed<T> Now(T value, CpnTime clock) => new(value, clock);

    /// <summary>Creates a token available <paramref name="delay"/> units after the current clock.</summary>
    public static Timed<T> After(T value, CpnTime clock, int delay) => new(value, clock + delay);

    public override string ToString() => $"{Value}{ReadyAt}";

    object ITimedToken.Colour => Value;
    object ITimedToken.WithReadyAt(CpnTime readyAt) => this with { ReadyAt = readyAt };
}

// ── Timed token access ────────────────────────────────────────────────────────

/// <summary>Public helpers for markings of timed places.</summary>
public static class TimedMultisetExtensions
{
    /// <summary>
    /// The untimed projection of a timed marking: every token <c>c@t</c> contributes one
    /// <c>c</c>. Handy in state-space predicates, which rarely care about time stamps.
    /// </summary>
    public static Multiset<T> Colours<T>(this Multiset<Timed<T>> marking) where T : notnull
        => Multiset.Of(marking.Select(t => t.Value));
}

/// <summary>
/// Token access for a timed place (Jensen &amp; Kristensen 2009, Chapter 10). The marking is a
/// timed multiset, represented as a <see cref="Multiset{T}"/> of <see cref="Timed{T}"/>; arc
/// expressions and variables range over the colours <typeparamref name="T"/>. A token can be
/// removed only when it is <em>ready</em>: its time stamp is ≤ the global clock.
/// </summary>
/// <remarks>
/// Because every demand on a timed place is a demand for colours, the enabling of a step does
/// not depend on the order in which arcs or binding elements are considered: a step is enabled
/// iff for every colour the place holds at least as many ready tokens as the step demands.
/// </remarks>
internal sealed class TimedAccess<T> : ITokenAccess<Timed<T>, T> where T : notnull
{
    public static readonly TimedAccess<T> Instance = new();

    private static readonly EqualityComparer<T> Eq = EqualityComparer<T>.Default;

    /// <summary>
    /// The distinct colours with at least <paramref name="atLeast"/> ready tokens, in
    /// first-seen order: the untimed projection of the ready part of the marking, which is
    /// what a binding element is enabled against ("colour enabled and ready").
    /// </summary>
    public IEnumerable<T> Colours(Multiset<Timed<T>> marking, CpnTime clock, int atLeast)
    {
        var counts = new Dictionary<T, int>(Eq);
        var order  = new List<T>();
        foreach (var token in marking.DistinctItems())
        {
            if (token.ReadyAt > clock) continue;
            if (!counts.TryGetValue(token.Value, out var n)) order.Add(token.Value);
            counts[token.Value] = n + marking.Count(token);
        }
        return order.Where(colour => counts[colour] >= atLeast);
    }

    /// <summary>
    /// Removes <paramref name="count"/> ready tokens of <paramref name="colour"/>, taking the
    /// tokens with the <b>smallest time stamps first</b>. Which ready token goes does not affect
    /// what is enabled afterwards — a ready token stays ready, the clock never runs backwards —
    /// only the time stamps left in the marking.
    /// </summary>
    public Multiset<Timed<T>>? Remove(Multiset<Timed<T>> marking, T colour, int count, CpnTime clock)
    {
        var ready = marking.DistinctItems()
            .Where(tok => tok.ReadyAt <= clock && Eq.Equals(tok.Value, colour))
            .OrderBy(tok => tok.ReadyAt);

        var remaining = marking;
        var need      = count;
        foreach (var tok in ready)
        {
            var take = Math.Min(need, marking.Count(tok));
            remaining = remaining.Remove(tok, take);
            need -= take;
            if (need == 0) return remaining;
        }
        return null;
    }
}

// ── TimedOutputArc<T> ────────────────────────────────────────────────────────

/// <summary>
/// Output arc to a timed place, <c>e @+ d</c>. Every produced token gets the time stamp
/// <c>clock + transition delay + arc delay</c> (Jensen &amp; Kristensen 2009, Section 10.1).
/// </summary>
internal sealed class TimedOutputArc<T>(
    Place<Timed<T>> place, Func<Multiset<T>> expr, Func<int> arcDelay, string inscription) : IOutputArc
    where T : notnull
{
    public IPlaceInternal Place => place;
    public string Inscription   => inscription;

    public object Produce(CpnTime clock, int transitionDelay)
    {
        var delay = transitionDelay + arcDelay();
        if (delay < 0)
            throw new InvalidOperationException(
                $"Negative time delay ({delay}) on output arc to '{place.Name}': time stamps cannot lie in the past.");

        var colours = expr();
        var tokens  = Multiset<Timed<T>>.Empty;
        foreach (var colour in colours.DistinctItems())
            tokens = tokens.Add(new Timed<T>(colour, clock + delay), colours.Count(colour));
        return tokens;
    }
}

// ── TimedCpnModel ─────────────────────────────────────────────────────────────

/// <summary>
/// Base class for timed CPN models (Jensen &amp; Kristensen 2009, Chapter 10): a CPN with a
/// global clock and timed places. The state of a timed model is its marking <em>and</em> the
/// clock, so <see cref="CpnModel.Reset"/>, <see cref="CpnModel.GetState"/> and
/// <see cref="CpnModel.SetState"/> cover both.
/// </summary>
/// <remarks>
/// <see cref="CpnSimulator"/> advances the clock when nothing is enabled at the current model
/// time; <see cref="TimedCpnSimulator"/> adds a time limit and reports the final time.
/// </remarks>
public abstract class TimedCpnModel : CpnModel
{
    private CpnTime _globalClock = CpnTime.Zero;

    protected TimedCpnModel(string? name = null) : base(name) { }

    /// <summary>The current value of the global clock.</summary>
    public CpnTime GlobalClock => _globalClock;

    internal override CpnTime Clock => _globalClock;

    /// <summary>Sets the global clock. The simulator only ever moves it forwards.</summary>
    internal void SetClock(CpnTime time) => _globalClock = time;

    /// <summary>
    /// Creates a timed place: a place of colour set <typeparamref name="T"/> whose tokens carry
    /// time stamps. Its arcs are <c>TimedInput</c> / <c>TimedOutput</c>.
    /// </summary>
    protected Place<Timed<T>> AddTimedPlace<T>(string name, Multiset<Timed<T>>? initial = null)
        where T : notnull
        => AddPlace(name, initial);

    /// <summary>
    /// The earliest time stamp later than <paramref name="afterClock"/> on any token of the
    /// model — the next model time at which more tokens become ready — or
    /// <see langword="null"/> when no token has a later time stamp.
    /// </summary>
    public CpnTime? GetNextReadyTime(CpnTime afterClock)
    {
        CpnTime? min = null;
        foreach (var place in Places)
        {
            var next = ((IPlaceInternal)place).NextTimeStampAfter(afterClock);
            if (next.HasValue && (min is null || next.Value < min.Value))
                min = next;
        }
        return min;
    }

    /// <summary>Resets every place to its initial marking and the global clock to zero.</summary>
    public override void Reset()
    {
        base.Reset();
        _globalClock = CpnTime.Zero;
    }

    public override CpnState GetState() => base.GetState().WithClock(_globalClock);

    public override void SetState(CpnState state)
    {
        base.SetState(state);
        if (state.Clock is { } clock) _globalClock = clock;
    }
}
