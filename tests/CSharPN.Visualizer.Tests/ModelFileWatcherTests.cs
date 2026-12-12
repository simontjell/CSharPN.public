using CSharPN.Visualizer.Server.Services;
using CSharPN.Visualizer.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CSharPN.Visualizer.Tests;

/// <summary>
/// File mode (<c>serve.sh model.cs</c>): one watcher serves every browser tab. A marking
/// belongs to one simulation, so each tab must simulate a model instance of its own.
/// </summary>
public sealed class ModelFileWatcherTests : IDisposable
{
    private const string ModelSource = """
        using CSharPN.Core;

        public class Countdown : CpnModel
        {
            public Countdown() : base("Countdown")
            {
                var todo = AddPlace("Todo", Multiset.Of(1, 2, 3));
                var done = AddPlace<int>("Done");
                var x = new Var<int>();
                AddTransition("Work").Input(todo, x).Output(done, () => x).Build();
            }
        }
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("csharpn-watcher-").FullName;
    private readonly string _file;

    public ModelFileWatcherTests()
    {
        _file = Path.Combine(_dir, "Countdown.cs");
        File.WriteAllText(_file, ModelSource);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private ModelFileWatcher CreateWatcher()
    {
        // The watcher reads its file from the environment once, in the constructor.
        Environment.SetEnvironmentVariable("CSHARPN_MODEL_FILE", _file);
        try
        {
            return new ModelFileWatcher(new CpnRoslynCompiler(), NullLogger<ModelFileWatcher>.Instance);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CSHARPN_MODEL_FILE", null);
        }
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Timed out waiting for {what}.");
            await Task.Delay(25);
        }
    }

    private static string Marking(SimulationService sim)
        => string.Join("; ", sim.Model!.Places.Select(p => $"{p.Name}={p.MarkingString}"));

    [Fact]
    public async Task Each_session_simulates_its_own_instance_of_the_model()
    {
        using var watcher = CreateWatcher();
        var first  = new SimulationService();
        var second = new SimulationService();
        watcher.Register(first);                 // present when the file is first compiled
        await watcher.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => first.Model != null, "the first session to get the model");
            watcher.Register(second);            // joins later, like a second tab
            await Until(() => second.Model != null, "the second session to get the model");

            second.Model.Should().NotBeSameAs(first.Model);

            var initial = Marking(second);
            (await first.StepAsync()).Should().BeTrue();

            Marking(first).Should().NotBe(initial);
            Marking(second).Should().Be(initial, "a step in one tab must not change another tab");
            second.StepCount.Should().Be(0);
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_reload_keeps_each_sessions_own_marking()
    {
        using var watcher = CreateWatcher();
        var first  = new SimulationService();
        var second = new SimulationService();
        watcher.Register(first);
        watcher.Register(second);
        await watcher.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => first.Model != null && second.Model != null, "both sessions to get the model");
            var untouched = Marking(second);
            (await first.StepAsync()).Should().BeTrue();
            var stepped = Marking(first);
            var (before1, before2) = (first.Model, second.Model);

            File.WriteAllText(_file, ModelSource + "\n// saved again\n");
            await Until(() => !ReferenceEquals(first.Model, before1) && !ReferenceEquals(second.Model, before2),
                "both sessions to be reloaded");

            second.Model.Should().NotBeSameAs(first.Model);
            Marking(first).Should().Be(stepped);
            Marking(second).Should().Be(untouched);
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }

    // A file with an abstract model and two concrete ones, like the lease lock example.
    private const string TwoModelsSource = """
        using CSharPN.Core;

        public abstract class Counter : CpnModel
        {
            protected Counter(int tokens) : base("Counter")
            {
                var todo = AddPlace("Todo", Multiset.Of(Enumerable.Range(1, tokens)));
                var done = AddPlace<int>("Done");
                var x = new Var<int>();
                AddTransition("Work").Input(todo, x).Output(done, () => x).Build();
            }
        }

        public sealed class Short() : Counter(1);
        public sealed class Long()  : Counter(4);
        """;

    private static int Tokens(SimulationService sim)
        => sim.Model!.Places.Single(p => p.Name == "Todo").TotalTokenCount;

    [Fact]
    public async Task A_file_with_one_model_offers_no_choice()
    {
        using var watcher = CreateWatcher();
        var sim = new SimulationService();
        watcher.Register(sim);
        await watcher.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => sim.Model != null, "the session to get the model");

            sim.FileModels.Should().BeEmpty();
            sim.ModelName.Should().Be("Countdown");
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_file_with_several_models_lets_each_session_choose_one()
    {
        File.WriteAllText(_file, TwoModelsSource);
        using var watcher = CreateWatcher();
        var first  = new SimulationService();
        var second = new SimulationService();
        watcher.Register(first);
        watcher.Register(second);
        await watcher.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => first.Model != null && second.Model != null, "both sessions to get the model");
            first.FileModels.Should().Equal("Short", "Long");
            first.ModelName.Should().Be("Short", "the first model of the file is the default");

            await first.ChooseFileModel!("Long");

            first.ModelName.Should().Be("Long");
            Tokens(first).Should().Be(4);
            first.LayoutFilePath.Should().EndWith(".Long.layout");
            second.ModelName.Should().Be("Short", "the choice belongs to one tab");
            Tokens(second).Should().Be(1);
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_reload_keeps_the_chosen_model_and_falls_back_when_it_is_gone()
    {
        File.WriteAllText(_file, TwoModelsSource);
        using var watcher = CreateWatcher();
        var sim = new SimulationService();
        watcher.Register(sim);
        await watcher.StartAsync(CancellationToken.None);
        try
        {
            await Until(() => sim.Model != null, "the session to get the model");
            await sim.ChooseFileModel!("Long");
            var before = sim.Model;

            File.WriteAllText(_file, TwoModelsSource + "\n// saved again\n");
            await Until(() => !ReferenceEquals(sim.Model, before), "the session to be reloaded");
            sim.ModelName.Should().Be("Long");
            Tokens(sim).Should().Be(4);

            File.WriteAllText(_file, TwoModelsSource.Replace("public sealed class Long()  : Counter(4);", ""));
            await Until(() => sim.ModelName != "Long", "the session to fall back");
            sim.ModelName.Should().Be("Countdown", "a single model is named after its file");
            Tokens(sim).Should().Be(1);
            sim.FileModels.Should().BeEmpty();
        }
        finally
        {
            await watcher.StopAsync(CancellationToken.None);
        }
    }
}
