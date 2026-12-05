using System.Collections;
using System.Text;

namespace CSharPN.Core;

/// <summary>
/// Immutable multiset (bag) of typed tokens.
/// The fundamental data structure for CPN place markings.
/// </summary>
public sealed class Multiset<T> : IEnumerable<T>, IEquatable<Multiset<T>>
    where T : notnull
{
    private static readonly EqualityComparer<T> Eq = EqualityComparer<T>.Default;

    public static readonly Multiset<T> Empty = new(new Dictionary<T, int>(Eq));

    private readonly Dictionary<T, int> _data;

    private Multiset(Dictionary<T, int> data) => _data = data;

    /// <summary>Builds a multiset from a sequence in one pass (duplicates become multiplicity).</summary>
    internal static Multiset<T> From(IEnumerable<T> items)
    {
        var d = new Dictionary<T, int>(Eq);
        foreach (var item in items)
            d[item] = (d.TryGetValue(item, out var n) ? n : 0) + 1;
        return d.Count == 0 ? Empty : new Multiset<T>(d);
    }

    /// <summary>How many copies of <paramref name="item"/> are in this multiset.</summary>
    public int Count(T item) => _data.TryGetValue(item, out var n) ? n : 0;

    /// <summary>Total number of tokens (sum of all multiplicities).</summary>
    public int TotalCount => _data.Values.Sum();

    public bool IsEmpty => _data.Count == 0;

    /// <summary>Each distinct token value (without repetition).</summary>
    public IEnumerable<T> DistinctItems() => _data.Keys;

    // ── Builders ─────────────────────────────────────────────────────────────

    public Multiset<T> Add(T item, int count = 1)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive.");
        var d = new Dictionary<T, int>(_data, Eq);
        d[item] = (d.TryGetValue(item, out var n) ? n : 0) + count;
        return new Multiset<T>(d);
    }

    public Multiset<T> Remove(T item, int count = 1)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive.");
        var current = Count(item);
        if (current < count)
            throw new InvalidOperationException(
                $"Cannot remove {count} copies of '{item}' from multiset that only has {current}.");
        var d = new Dictionary<T, int>(_data, Eq);
        if (current == count) d.Remove(item);
        else d[item] = current - count;
        return new Multiset<T>(d);
    }

    // ── Operators ─────────────────────────────────────────────────────────────

    /// <summary>Multiset union (add all tokens from both sides).</summary>
    public static Multiset<T> operator +(Multiset<T> a, Multiset<T> b)
    {
        var d = new Dictionary<T, int>(a._data, Eq);
        foreach (var kvp in b._data)
            d[kvp.Key] = (d.TryGetValue(kvp.Key, out var n) ? n : 0) + kvp.Value;
        return new Multiset<T>(d);
    }

    /// <summary>Multiset difference. Throws if b is not a subset of a.</summary>
    public static Multiset<T> operator -(Multiset<T> a, Multiset<T> b)
    {
        var d = new Dictionary<T, int>(a._data, Eq);
        foreach (var kvp in b._data)
        {
            var have = d.TryGetValue(kvp.Key, out var c) ? c : 0;
            if (have < kvp.Value)
                throw new InvalidOperationException(
                    $"Multiset subtraction underflow for '{kvp.Key}': have {have}, removing {kvp.Value}.");
            if (have == kvp.Value) d.Remove(kvp.Key);
            else d[kvp.Key] = have - kvp.Value;
        }
        return new Multiset<T>(d);
    }

    /// <summary>Scalar multiplication.</summary>
    public static Multiset<T> operator *(int n, Multiset<T> m)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), "Scalar must be non-negative.");
        if (n == 0) return Empty;
        var d = new Dictionary<T, int>(Eq);
        foreach (var kvp in m._data) d[kvp.Key] = kvp.Value * n;
        return new Multiset<T>(d);
    }

    /// <summary>True if every token in <paramref name="a"/> also exists in <paramref name="b"/> with at least as high multiplicity.</summary>
    public static bool operator <=(Multiset<T> a, Multiset<T> b)
    {
        foreach (var kvp in a._data)
            if (b.Count(kvp.Key) < kvp.Value)
                return false;
        return true;
    }

    public static bool operator >=(Multiset<T> a, Multiset<T> b) => b <= a;

    // ── Enumeration ───────────────────────────────────────────────────────────

    /// <summary>Flat iteration: each token yielded once per multiplicity.</summary>
    public IEnumerator<T> GetEnumerator()
    {
        foreach (var kvp in _data)
            for (int i = 0; i < kvp.Value; i++)
                yield return kvp.Key;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // ── Equality ──────────────────────────────────────────────────────────────

    public bool Equals(Multiset<T>? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_data.Count != other._data.Count) return false;
        foreach (var kvp in _data)
            if (!other._data.TryGetValue(kvp.Key, out var n) || n != kvp.Value)
                return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is Multiset<T> m && Equals(m);

    /// <summary>
    /// Order-independent hash code: XOR of all (token, count) pair hashes.
    /// Suitable for use as dictionary key in state-space exploration.
    /// </summary>
    public override int GetHashCode()
    {
        int hash = 0;
        foreach (var kvp in _data)
            hash ^= HashCode.Combine(kvp.Key, kvp.Value);
        return hash;
    }

    public static bool operator ==(Multiset<T>? a, Multiset<T>? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(Multiset<T>? a, Multiset<T>? b) => !(a == b);

    // ── Display ───────────────────────────────────────────────────────────────

    /// <summary>
    /// CPN ML notation, as CPN Tools shows markings: <c>3`true++2`false</c> — every element with
    /// its count (also a count of 1), joined by the multiset sum <c>++</c>. Strings are quoted
    /// (<c>1`"abc"</c>), so the empty string shows as <c>1`""</c> rather than as nothing.
    /// </summary>
    public override string ToString() => _data.Count == 0 ? "∅" : string.Join("++", Terms());

    /// <summary>
    /// The terms of <see cref="ToString"/>, one per distinct colour: <c>3`true</c>, <c>2`false</c>.
    /// For displays that put each term on a line of its own, as CPN Tools does in a marking box.
    /// </summary>
    /// <remarks>
    /// The terms come in a canonical order (see <see cref="ColourOrder"/>), so equal multisets
    /// print the same however they were built.
    /// </remarks>
    public IReadOnlyList<string> Terms()
        => ColourOrder.Sort(_data.Keys).Select(c => $"{_data[c]}`{Multiset.FormatValue(c)}").ToList();
}

/// <summary>
/// The order in which the colours of a multiset are <em>shown</em>: the natural order of the
/// colour set when it has one (<see cref="IComparable{T}"/>: numbers, strings, enums, tuples
/// of those, time-stamped tokens), otherwise the order of the colours' text. It has no
/// bearing on the semantics; a multiset is unordered.
/// </summary>
internal static class ColourOrder
{
    public static IReadOnlyList<T> Sort<T>(IEnumerable<T> colours) where T : notnull
    {
        var list = colours.ToList();
        list.Sort(Compare);
        return list;
    }

    public static int Compare<T>(T x, T y) where T : notnull
    {
        if (x is string sx && y is string sy)
            return string.CompareOrdinal(sx, sy);   // the same order on every machine
        if (Natural<T>.Exists)
        {
            try { return Comparer<T>.Default.Compare(x, y); }
            catch (ArgumentException) { }           // e.g. a tuple with a component that has no order
        }
        return string.CompareOrdinal(Multiset.FormatValue(x), Multiset.FormatValue(y));
    }

    /// <summary>The same order for colours that are only known as objects.</summary>
    public static int CompareBoxed(object x, object y)
    {
        if (x is string sx && y is string sy) return string.CompareOrdinal(sx, sy);
        if (x is IComparable cx && x.GetType() == y.GetType())
        {
            try { return cx.CompareTo(y); }
            catch (ArgumentException) { }
        }
        return string.CompareOrdinal(Multiset.FormatValue(x), Multiset.FormatValue(y));
    }

    private static class Natural<T>
    {
        public static readonly bool Exists =
            typeof(IComparable<T>).IsAssignableFrom(typeof(T)) || typeof(IComparable).IsAssignableFrom(typeof(T));
    }
}

/// <summary>Non-generic factory and helper methods for <see cref="Multiset{T}"/>.</summary>
public static class Multiset
{
    /// <summary>Creates a multiset from a sequence of tokens (duplicates become multiplicity).</summary>
    public static Multiset<T> Of<T>(params T[] items) where T : notnull => Multiset<T>.From(items);

    /// <summary>Creates a multiset from an enumerable.</summary>
    public static Multiset<T> Of<T>(IEnumerable<T> items) where T : notnull => Multiset<T>.From(items);

    /// <summary>Creates a multiset with <paramref name="times"/> copies of <paramref name="item"/>.</summary>
    public static Multiset<T> Repeat<T>(T item, int times) where T : notnull =>
        times == 0 ? Multiset<T>.Empty : Multiset<T>.Empty.Add(item, times);

    public static Multiset<T> Empty<T>() where T : notnull => Multiset<T>.Empty;

    /// <summary>
    /// A colour shown as CPN ML writes it: strings quoted (<c>"abc"</c>, <c>""</c>), booleans in
    /// lower case (<c>true</c>), anything else by its <c>ToString()</c>. Used for markings and for
    /// constants in arc inscriptions.
    /// </summary>
    internal static string FormatValue(object? value) => value switch
    {
        null     => "null",
        string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"",
        bool b   => b ? "true" : "false",
        _        => value.ToString() ?? "",
    };
}
