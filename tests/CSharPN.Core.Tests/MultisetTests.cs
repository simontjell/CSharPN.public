using CSharPN.Core;
using FluentAssertions;
using Xunit;

namespace CSharPN.Core.Tests;

public class MultisetTests
{
    // ── Factory ───────────────────────────────────────────────────────────────

    [Fact]
    public void Of_creates_correct_multiplicities()
    {
        var m = Multiset.Of(1, 2, 2, 3);
        m.Count(1).Should().Be(1);
        m.Count(2).Should().Be(2);
        m.Count(3).Should().Be(1);
        m.TotalCount.Should().Be(4);
    }

    [Fact]
    public void Empty_has_zero_total_count()
    {
        Multiset<int>.Empty.TotalCount.Should().Be(0);
        Multiset<int>.Empty.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Repeat_creates_n_copies()
    {
        var m = Multiset.Repeat("x", 5);
        m.Count("x").Should().Be(5);
        m.TotalCount.Should().Be(5);
    }

    [Fact]
    public void Repeat_zero_returns_empty()
    {
        (Multiset.Repeat(42, 0) == Multiset<int>.Empty).Should().BeTrue();
    }

    // ── Add / Remove ──────────────────────────────────────────────────────────

    [Fact]
    public void Add_increases_count()
    {
        var m = Multiset.Of(1, 2).Add(2);
        m.Count(2).Should().Be(2);
    }

    [Fact]
    public void Remove_decreases_count()
    {
        var m = Multiset.Of(1, 2, 2).Remove(2);
        m.Count(2).Should().Be(1);
    }

    [Fact]
    public void Remove_last_copy_eliminates_item()
    {
        var m = Multiset.Of(1).Remove(1);
        m.Count(1).Should().Be(0);
        m.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Remove_more_than_available_throws()
    {
        var m = Multiset.Of(1);
        var act = () => m.Remove(1, 2);
        act.Should().Throw<InvalidOperationException>();
    }

    // ── Operators ─────────────────────────────────────────────────────────────

    [Fact]
    public void Plus_operator_unions_multisets()
    {
        var a = Multiset.Of(1, 2);
        var b = Multiset.Of(2, 3);
        var result = a + b;
        result.Count(1).Should().Be(1);
        result.Count(2).Should().Be(2);
        result.Count(3).Should().Be(1);
    }

    [Fact]
    public void Minus_operator_removes_tokens()
    {
        var a = Multiset.Of(1, 2, 2, 3);
        var b = Multiset.Of(2);
        var result = a - b;
        result.Count(2).Should().Be(1);
        result.Count(1).Should().Be(1);
        result.Count(3).Should().Be(1);
    }

    [Fact]
    public void Minus_operator_throws_on_underflow()
    {
        var a = Multiset.Of(1);
        var b = Multiset.Of(1, 1);
        var act = () => _ = a - b;
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Scalar_multiply_scales_all_counts()
    {
        var m = Multiset.Of(1, 2, 2);
        var result = 3 * m;
        result.Count(1).Should().Be(3);
        result.Count(2).Should().Be(6);
    }

    [Fact]
    public void Scalar_multiply_by_zero_returns_empty()
    {
        (0 * Multiset.Of(1, 2) == Multiset<int>.Empty).Should().BeTrue();
    }

    [Fact]
    public void Subset_operator_true_when_subset()
    {
        var a = Multiset.Of(1, 2);
        var b = Multiset.Of(1, 2, 3);
        (a <= b).Should().BeTrue();
    }

    [Fact]
    public void Subset_operator_false_when_not_subset()
    {
        var a = Multiset.Of(1, 2, 2);
        var b = Multiset.Of(1, 2);
        (a <= b).Should().BeFalse();
    }

    [Fact]
    public void Empty_is_subset_of_everything()
    {
        (Multiset<int>.Empty <= Multiset.Of(1)).Should().BeTrue();
    }

    // ── Equality and hashing ──────────────────────────────────────────────────

    [Fact]
    public void Equality_is_structural_and_order_independent()
    {
        var a = Multiset.Of(1, 2, 2);
        var b = Multiset.Of(2, 1, 2);
        (a == b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public void Different_multiplicities_are_not_equal()
    {
        (Multiset.Of(1, 1) != Multiset.Of(1)).Should().BeTrue();
    }

    [Fact]
    public void Empty_equals_empty()
    {
        (Multiset.Of<string>() == Multiset<string>.Empty).Should().BeTrue();
    }

    [Fact]
    public void Equality_operators_accept_null()
    {
        Multiset<int>? none = null;
        (none == Multiset<int>.Empty).Should().BeFalse();
        (Multiset<int>.Empty != none).Should().BeTrue();
        (none == null).Should().BeTrue();
    }

    // ── Enumeration ───────────────────────────────────────────────────────────

    [Fact]
    public void Enumeration_yields_tokens_with_multiplicity()
    {
        var m = Multiset.Of(1, 2, 2);
        m.OrderBy(x => x).Should().Equal(new[] { 1, 2, 2 });
    }

    [Fact]
    public void DistinctItems_returns_each_value_once()
    {
        var m = Multiset.Of(1, 2, 2, 3);
        m.DistinctItems().OrderBy(x => x).Should().Equal(new[] { 1, 2, 3 });
    }

    // ── ToString ──────────────────────────────────────────────────────────────

    [Fact]
    public void ToString_of_empty_is_empty_set_symbol()
    {
        Multiset<int>.Empty.ToString().Should().Be("∅");
    }

    [Fact]
    public void ToString_includes_multiplicity_prefix_when_count_gt_1()
    {
        var m = Multiset.Repeat(42, 3);
        m.ToString().Should().Contain("3`42");
    }

    [Fact]
    public void ToString_quotes_strings_so_the_empty_string_is_visible()
    {
        Multiset.Of("").ToString().Should().Be("1`\"\"");
        Multiset.Repeat("ab", 2).ToString().Should().Be("2`\"ab\"");
    }

    [Fact]
    public void ToString_escapes_quotes_inside_strings()
    {
        Multiset.Of("say \"hi\"").ToString().Should().Be("1`\"say \\\"hi\\\"\"");
    }

    [Fact]
    public void ToString_uses_CPN_ML_notation_with_explicit_counts_and_double_plus()
    {
        // CPN Tools: 2`false++3`true; a count of 1 is shown too.
        Multiset.Repeat(true, 3).Add(false, 2).ToString().Should().Be("2`false++3`true");
        Multiset.Of(1, 2).ToString().Should().Be("1`1++1`2");
    }

    private enum Light { Red, Amber, Green }
    private sealed record Job(int Id);

    [Fact]
    public void ToString_is_canonical_so_equal_multisets_print_the_same()
    {
        Multiset.Of(2, 3, 1).ToString().Should().Be("1`1++1`2++1`3");
        Multiset.Of(2, 3, 1).ToString().Should().Be(Multiset.Of(1, 2, 3).ToString());
        Multiset.Of(10, 9).ToString().Should().Be("1`9++1`10", "numbers are ordered as numbers, not as text");
        Multiset.Of("b", "a", "B").ToString().Should().Be("1`\"B\"++1`\"a\"++1`\"b\"");
        Multiset.Of(Light.Green, Light.Red).ToString().Should().Be("1`Red++1`Green");
        Multiset.Of((2, "x"), (1, "y")).ToString().Should().Be("1`(1, y)++1`(2, x)");
    }

    [Fact]
    public void A_colour_set_without_a_natural_order_is_ordered_by_its_text()
    {
        var a = Multiset.Of(new Job(2), new Job(1));
        var b = Multiset.Of(new Job(1), new Job(2));
        a.ToString().Should().Be(b.ToString());
        a.Terms().Should().Equal("1`Job { Id = 1 }", "1`Job { Id = 2 }");
    }

    [Fact]
    public void A_timed_multiset_is_ordered_by_colour_and_then_by_time_stamp()
    {
        var m = Multiset.Of(Timed<int>.At(2, 0), Timed<int>.At(1, 10), Timed<int>.At(1, 5));
        m.Terms().Should().Equal("1`1@5", "1`1@10", "1`2@0");

        var jobs = Multiset.Of(Timed<Job>.At(new Job(2), 0), Timed<Job>.At(new Job(1), 3));
        jobs.Terms().Should().Equal("1`Job { Id = 1 }@3", "1`Job { Id = 2 }@0");
    }

    [Fact]
    public void Terms_are_the_parts_of_ToString_and_keep_a_plus_plus_inside_a_string_intact()
    {
        var m = Multiset.Of("a++b").Add("c", 2);
        m.Terms().Should().Equal("1`\"a++b\"", "2`\"c\"");
        string.Join("++", m.Terms()).Should().Be(m.ToString());
        Multiset<int>.Empty.Terms().Should().BeEmpty();
    }
}
