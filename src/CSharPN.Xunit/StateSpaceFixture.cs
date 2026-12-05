using System.Collections.Concurrent;
using CSharPN.Analysis;
using CSharPN.Core;

namespace CSharPN.Xunit;

/// <summary>
/// An xUnit class fixture that holds a model and its state space, generated once and shared
/// by every test of the class — and by every other class that uses the same fixture type —
/// so a suite of property tests pays for one generation.
/// </summary>
/// <typeparam name="TModel">The model. It needs a parameterless constructor unless
/// <see cref="CreateModel"/> is overridden.</typeparam>
/// <example>
/// <code>
/// public sealed class LockSpace : StateSpaceFixture&lt;FencedLeaseLock&gt;
/// {
///     protected override StateSpaceOptions Options =&gt; new() { MaxStates = 50_000 };
/// }
///
/// public class LockProperties(LockSpace fx) : IClassFixture&lt;LockSpace&gt;
/// {
///     [Fact]
///     public void Storage_never_goes_back_in_time() =&gt;
///         CpnAssert.Always(fx.Space, s =&gt; ..., "fencing");
/// }
/// </code>
/// </example>
/// <remarks>
/// The state space is generated lazily, on first access to <see cref="Space"/>, so a model
/// that cannot be explored (an inscription throws in a reachable marking) fails the tests
/// that use it with a <see cref="StateSpaceException"/> and its trace, rather than failing
/// the construction of the fixture.
/// </remarks>
public class StateSpaceFixture<TModel> where TModel : CpnModel
{
    private static readonly ConcurrentDictionary<Type, Lazy<(CpnModel Model, StateSpace Space)>> Cache = new();

    private readonly Lazy<(CpnModel Model, StateSpace Space)> _entry;

    public StateSpaceFixture()
    {
        _entry = Cache.GetOrAdd(GetType(), _ => new Lazy<(CpnModel, StateSpace)>(() =>
        {
            var model = CreateModel();
            return (model, StateSpace.Generate(model, Options));
        }, LazyThreadSafetyMode.ExecutionAndPublication));
    }

    /// <summary>Options for the generation. Override to set limits.</summary>
    protected virtual StateSpaceOptions Options => new();

    /// <summary>Creates the model instance. Override for models whose constructor takes arguments.</summary>
    protected virtual TModel CreateModel() => Activator.CreateInstance<TModel>();

    /// <summary>
    /// The model the state space was generated from. Its places are the handles that
    /// predicates pass to <see cref="StateNode.Marking{T}(Place{T})"/>.
    /// </summary>
    public TModel Model => (TModel)_entry.Value.Model;

    /// <summary>The state space.</summary>
    public StateSpace Space => _entry.Value.Space;

    /// <summary>The standard report of the state space.</summary>
    public StateSpaceReport Report => Space.Report();
}
