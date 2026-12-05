using CSharPN.Visualizer.Services;
using FluentAssertions;
using Xunit;

namespace CSharPN.Visualizer.Tests;

public class ModelCatalogTests
{
    public static TheoryData<string> ModelNames()
    {
        var data = new TheoryData<string>();
        foreach (var e in new ModelCatalog().Models) data.Add(e.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(ModelNames))]
    public void Every_built_in_model_builds_with_named_variables(string name)
    {
        var model = new ModelCatalog().Models.Single(e => e.Name == name).Factory();
        model.Transitions.Should().NotBeEmpty();
        model.Transitions.SelectMany(t => t.VariableNames).Should().NotContain("");
    }

    /// <summary>
    /// Inscriptions are derived from the C# expressions, so they show the variables by the
    /// names the binding elements use, without <c>.Val</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(ModelNames))]
    public void Every_inscription_is_derived_from_its_expression(string name)
    {
        var model = new ModelCatalog().Models.Single(e => e.Name == name).Factory();
        var labels = model.Transitions
            .SelectMany(t => t.GetArcViews().Select(a => a.Inscription).Append(t.GuardLabel))
            .ToList();
        labels.Should().NotContain(l => l.Contains(".Val"));

        foreach (var t in model.Transitions)
        {
            var words = t.GetArcViews().Select(a => a.Inscription).Append(t.GuardLabel)
                .SelectMany(l => System.Text.RegularExpressions.Regex.Matches(l, @"(?<![\w.])[a-z]\w*").Select(m => m.Value))
                .Where(w => w is not ("new" or "true" or "false"));
            words.Should().BeSubsetOf(t.VariableNames, $"inscriptions of {t.Name} may only name its variables");
        }
    }

    /// <summary>
    /// A resource that is handed back is the one that was taken: however long the model
    /// runs, the tokens of a resource place are the ones it started with.
    /// </summary>
    [Theory]
    [InlineData("Dining Philosophers (3)", "Forks")]
    [InlineData("Producer-Consumer", "FreeSlots")]
    [InlineData("Resource Allocation", "R2")]
    [InlineData("Service Queue (Timed)", "Idle")]
    [InlineData("Job Shop (Hierarchical)", "Workers_DeptA")]
    public void A_resource_keeps_its_identity(string name, string resourcePlace)
    {
        var model = new ModelCatalog().Models.Single(e => e.Name == name).Factory();
        var place = model.Places.Single(p => p.Name == resourcePlace);
        var initial = place.MarkingTerms.Order().ToList();
        var sim = new CSharPN.Core.CpnSimulator(model, new Random(1));

        for (int step = 0; step < 200; step++)
        {
            if (!sim.Step()) break;
            if (place.TotalTokenCount == initial.Count)
                place.MarkingTerms.Order().Should().Equal(initial, $"after step {step + 1}");
        }
    }
}
