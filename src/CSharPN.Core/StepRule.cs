namespace CSharPN.Core;

/// <summary>
/// The enabling rule and the occurrence rule for steps (Jensen &amp; Kristensen 2009,
/// Definitions 4.4 and 4.5), in one place. A single binding element is the step
/// <c>1`(t,b)</c>, so <see cref="Transition.IsEnabled"/> and <see cref="Transition.Fire"/>
/// use the same code as <see cref="CpnModel.IsEnabled(IReadOnlyList{BindingSnapshot})"/> and
/// <see cref="CpnModel.Occur(IReadOnlyList{BindingSnapshot})"/>.
/// </summary>
internal static class StepRule
{
    /// <summary>What the occurrence of a step does to the marking.</summary>
    /// <param name="AfterRemoval"><c>M(p) − Σ E(p,t)⟨b⟩</c> for every input place of the step.</param>
    /// <param name="Produced"><c>E(t,p)⟨b⟩</c> per output arc of every binding element.</param>
    internal sealed record Effect(
        Dictionary<IPlace, object> AfterRemoval,
        List<(IPlaceInternal Place, object Tokens)> Produced);

    /// <summary>
    /// Definition 4.4: the step is enabled iff <c>∀(t,b) ∈ Y: G(t)⟨b⟩</c> and
    /// <c>∀p ∈ P: Σ_{(t,b)∈Y} E(p,t)⟨b⟩ ≤ M(p)</c>. The sum is compared with <c>M(p)</c> by
    /// subtracting every demand, cumulatively, from what is left of the marking.
    /// Returns the effect of the step, or <see langword="null"/> when it is not enabled.
    /// With <paramref name="produce"/> the output arc expressions are evaluated as well;
    /// nothing is written to any place.
    /// </summary>
    public static Effect? TryCompute(IReadOnlyList<BindingSnapshot> step, bool produce)
    {
        var remaining = new Dictionary<IPlace, object>(ReferenceEqualityComparer.Instance);
        var produced  = new List<(IPlaceInternal, object)>();

        foreach (var be in step)
        {
            be.ApplyBindings();
            try
            {
                if (!be.Transition.EvaluateGuard()) return null;
                var after = be.Transition.TryConsumeAll(remaining);
                if (after is null) return null;
                remaining = after;
                if (produce) produced.AddRange(be.Transition.Produce());
            }
            finally
            {
                be.ClearBindings();
            }
        }
        return new Effect(remaining, produced);
    }

    /// <summary>
    /// Definition 4.5: <c>M₂(p) = (M₁(p) − Σ E(p,t)⟨b⟩) + Σ E(t,p)⟨b⟩</c>. Every arc expression
    /// was evaluated by <see cref="TryCompute"/>, so the occurrence is atomic.
    /// </summary>
    public static void Apply(Effect effect)
    {
        foreach (var (place, marking) in effect.AfterRemoval)
            ((IPlaceInternal)place).SetMarkingObject(marking);
        foreach (var (place, tokens) in effect.Produced)
            place.SetMarkingObject(place.AddMarkingObject(place.GetMarkingObject(), tokens));
    }
}
