using System.Reflection;
using CSharPN.Core;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace CSharPN.Xunit;

/// <summary>
/// Theory data: the names of the transitions of a model, one test case per transition.
/// Turns a property of a single transition — "can occur", "is live" — into a row per
/// transition in the test explorer, so a failure names the transition.
/// </summary>
/// <example>
/// <code>
/// [Theory, TransitionsOf(typeof(FencedLeaseLock))]
/// public void No_transition_is_dead(string transition) =&gt; CpnAssert.CanOccur(fx.Space, transition);
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class TransitionsOfAttribute(Type modelType) : DataAttribute
{
    /// <summary>Transition names to leave out.</summary>
    public string[] Except { get; set; } = [];

    public override IEnumerable<object[]> GetData(MethodInfo testMethod)
        => ModelData.Create(modelType).Transitions
               .Select(t => t.Name).Except(Except).Distinct()
               .Select(n => new object[] { n });
}

/// <summary>
/// Theory data: the names of the places of a model, one test case per place. Resolve the
/// place in the test with <see cref="ModelData.Place"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class PlacesOfAttribute(Type modelType) : DataAttribute
{
    /// <summary>Place names to leave out.</summary>
    public string[] Except { get; set; } = [];

    public override IEnumerable<object[]> GetData(MethodInfo testMethod)
        => ModelData.Create(modelType).Places
               .Select(p => p.Name).Except(Except).Distinct()
               .Select(n => new object[] { n });
}

/// <summary>Helpers for data-driven tests over a model's structure.</summary>
public static class ModelData
{
    internal static CpnModel Create(Type modelType)
    {
        if (!typeof(CpnModel).IsAssignableFrom(modelType))
            throw new ArgumentException($"{modelType.Name} is not a CpnModel.", nameof(modelType));
        return (CpnModel)Activator.CreateInstance(modelType)!;
    }

    /// <summary>The place of <paramref name="model"/> named <paramref name="name"/>.</summary>
    public static IPlace Place(this CpnModel model, string name)
        => model.Places.FirstOrDefault(p => p.Name == name)
           ?? throw new ArgumentException($"Model '{model.Name}' has no place named '{name}'.", nameof(name));
}

/// <summary>Writing analysis results to the xUnit test output.</summary>
public static class TestOutputExtensions
{
    /// <summary>Writes the standard state space report (visible in the test runner's output pane).</summary>
    public static void WriteReport(this ITestOutputHelper output, Analysis.StateSpace space)
        => output.WriteLine(space.Report().ToString());

    /// <summary>Writes a trace, e.g. a witness the test wants to show.</summary>
    public static void WriteTrace(this ITestOutputHelper output, Analysis.Trace trace)
        => output.WriteLine(trace.ToString());
}
