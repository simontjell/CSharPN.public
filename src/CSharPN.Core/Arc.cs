namespace CSharPN.Core;

// ── Token access: how a place hands out tokens of a colour ───────────────────

/// <summary>
/// How the tokens of a place are selected by <em>colour</em>. Arc expressions denote
/// colours; a place stores tokens. On an untimed place the two coincide. On a timed place
/// a token is a colour with a time stamp, an arc expression still denotes colours only
/// (Jensen &amp; Kristensen 2009, Chapter 10), and only <em>ready</em> tokens — time stamp ≤
/// the global clock — can be removed.
/// </summary>
/// <typeparam name="TToken">What the place stores (<c>T</c>, or <c>Timed&lt;T&gt;</c>).</typeparam>
/// <typeparam name="TColour">What arc expressions and variables range over (<c>T</c>).</typeparam>
internal interface ITokenAccess<TToken, TColour>
    where TToken : notnull
    where TColour : notnull
{
    /// <summary>The distinct colours of which at least <paramref name="atLeast"/> tokens can be removed.</summary>
    IEnumerable<TColour> Colours(Multiset<TToken> marking, CpnTime clock, int atLeast);

    /// <summary>
    /// The marking without <paramref name="count"/> tokens of <paramref name="colour"/>, or
    /// <see langword="null"/> when it does not hold that many removable tokens of the colour.
    /// </summary>
    Multiset<TToken>? Remove(Multiset<TToken> marking, TColour colour, int count, CpnTime clock);
}

/// <summary>Untimed place: a token is its colour, and every token can be removed.</summary>
internal sealed class UntimedAccess<T> : ITokenAccess<T, T> where T : notnull
{
    public static readonly UntimedAccess<T> Instance = new();

    public IEnumerable<T> Colours(Multiset<T> marking, CpnTime clock, int atLeast)
        => marking.DistinctItems().Where(c => marking.Count(c) >= atLeast);

    public Multiset<T>? Remove(Multiset<T> marking, T colour, int count, CpnTime clock)
        => marking.Count(colour) >= count ? marking.Remove(colour, count) : null;
}

// ── Input arcs ────────────────────────────────────────────────────────────────

/// <summary>
/// An input arc <c>a = (p, t)</c> with arc expression <c>E(a)</c> (Jensen &amp; Kristensen
/// 2009, Definition 4.2 (8)).
/// </summary>
/// <remarks>
/// Two roles are separated:
/// <list type="bullet">
///   <item><description>
///   A <b>pattern arc</b> (<see cref="Variable"/> non-null) has the inscription
///   <c>n`v</c> and can bind its variable: during binding enumeration it proposes the
///   colours of its place as values (<see cref="Candidates"/>). This is CPN Tools' rule that
///   a variable is bound from an input arc whose inscription is a pattern (here: a variable).
///   </description></item>
///   <item><description>
///   <b>Every</b> input arc evaluates its demand <c>E(a)⟨b⟩</c> under a complete binding
///   (<see cref="TryConsume"/>). The enabling rule (Definition 4.4) and the occurrence rule
///   (Definition 4.5) use nothing else, so the order in which arcs are declared never matters.
///   </description></item>
/// </list>
/// </remarks>
internal interface IInputArc
{
    /// <summary>The place <c>p</c> this arc removes tokens from.</summary>
    IPlaceInternal Place { get; }

    /// <summary>The arc inscription as shown in the visualizer.</summary>
    string Inscription { get; }

    /// <summary>The variable a pattern arc can bind; <see langword="null"/> for an expression arc.</summary>
    IVar? Variable { get; }

    /// <summary>
    /// Pattern arcs only: the values <see cref="Variable"/> can take given the tokens still
    /// <paramref name="available"/> on the place (a boxed marking).
    /// </summary>
    IEnumerable<object> Candidates(object available, CpnTime clock);

    /// <summary>
    /// Evaluates the arc expression under the current (complete) binding, <c>E(a)⟨b⟩</c>, and
    /// removes it from <paramref name="available"/>. Returns the remaining marking, or
    /// <see langword="null"/> when <paramref name="available"/> does not hold the demanded
    /// (and, on a timed place, ready) tokens.
    /// </summary>
    object? TryConsume(object available, CpnTime clock);
}

/// <summary>
/// Pattern input arc with inscription <c>count`var</c>: binds the variable to one colour of the
/// place and demands <c>count</c> tokens of it.
/// </summary>
internal sealed class PatternInputArc<TToken, TColour>(
    Place<TToken> place, Var<TColour> var, int count, ITokenAccess<TToken, TColour> access) : IInputArc
    where TToken : notnull
    where TColour : notnull
{
    private readonly int _count = count >= 1
        ? count
        : throw new ArgumentOutOfRangeException(nameof(count), "An arc demands at least one token.");

    public IPlaceInternal Place => place;
    public string Inscription   => _count == 1 ? var.Name : $"{_count}`{var.Name}";
    public IVar Variable        => var;

    public IEnumerable<object> Candidates(object available, CpnTime clock)
        => access.Colours((Multiset<TToken>)available, clock, _count).Cast<object>();

    public object? TryConsume(object available, CpnTime clock)
        => access.Remove((Multiset<TToken>)available, var.Val, _count, clock);
}

/// <summary>
/// Expression input arc: its inscription is an arbitrary multiset expression over the
/// transition's variables. It binds no variable and is evaluated only under a complete binding.
/// </summary>
internal sealed class ExprInputArc<TToken, TColour>(
    Place<TToken> place, Func<Multiset<TColour>> expr, string inscription,
    ITokenAccess<TToken, TColour> access) : IInputArc
    where TToken : notnull
    where TColour : notnull
{
    public IPlaceInternal Place => place;
    public string Inscription   => inscription;
    public IVar? Variable       => null;

    public IEnumerable<object> Candidates(object available, CpnTime clock)
        => throw new InvalidOperationException("Expression arcs do not bind variables.");

    public object? TryConsume(object available, CpnTime clock)
    {
        Multiset<TToken>? remaining = (Multiset<TToken>)available;
        var demand = expr();
        foreach (var colour in demand.DistinctItems())
        {
            remaining = access.Remove(remaining, colour, demand.Count(colour), clock);
            if (remaining is null) return null;
        }
        return remaining;
    }
}

// ── Output arcs ───────────────────────────────────────────────────────────────

/// <summary>An output arc <c>a = (t, p)</c> with arc expression <c>E(a)</c>.</summary>
internal interface IOutputArc
{
    /// <summary>The place <c>p</c> this arc adds tokens to.</summary>
    IPlaceInternal Place { get; }

    /// <summary>The arc inscription as shown in the visualizer.</summary>
    string Inscription { get; }

    /// <summary>
    /// Evaluates the arc expression under the current binding, <c>E(a)⟨b⟩</c>, and returns the
    /// produced tokens as a boxed marking of the place. Does not touch the place.
    /// </summary>
    /// <param name="clock">The global clock at the occurrence (zero in an untimed model).</param>
    /// <param name="transitionDelay">The transition's time delay for this occurrence.</param>
    object Produce(CpnTime clock, int transitionDelay);
}

/// <summary>Output arc to an untimed place: the tokens are the colours of the expression.</summary>
internal sealed class OutputArc<T>(Place<T> place, Func<Multiset<T>> expr, string inscription) : IOutputArc
    where T : notnull
{
    public IPlaceInternal Place => place;
    public string Inscription   => inscription;
    public object Produce(CpnTime clock, int transitionDelay) => expr();
}
